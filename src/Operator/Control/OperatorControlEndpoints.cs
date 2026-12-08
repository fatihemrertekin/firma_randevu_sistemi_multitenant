using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Server.Infrastructure;

namespace SubscriptionOperator.Control;

internal static class OperatorControlEndpoints
{
    private static readonly Regex DomainPattern = new(OperatorControlDb.DomainPattern, RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly string[] ReservedCodes = OperatorControlDb.ReservedCodes.Replace("'", "", StringComparison.Ordinal).Split(',');
    private static readonly string[] ReservedHosts = OperatorControlDb.ReservedHosts.Replace("'", "", StringComparison.Ordinal).Split(',');

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record DraftInput(string? Code, string? DisplayName, Guid ServerId, string? Domain, string? SubscriptionTargetId);

    private sealed record ServerDto(Guid Id, string Code, string DisplayName, string? CoolifyServerUuid,
        bool EnabledForProvisioning, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid Version);

    private sealed record InstallationDto(Guid Id, string Code, string DisplayName, Guid ServerId, string? Domain, string Status,
        string? SubscriptionTargetId, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid Version, string RoutingMode,
        bool OnboardingAvailable = false, bool LifecycleAvailable = false);

    internal static void AddOperatorControl(this WebApplicationBuilder builder)
    {
        CoolifyReadClient.Register(builder.Services);
        builder.Services.AddDbContext<OperatorControlDb>((services, options) =>
        {
            var configuration = services.GetRequiredService<IConfiguration>();
            var environment = services.GetRequiredService<IHostEnvironment>();
            OperatorControlDb.Configure(options, ControlConnection(configuration, environment));
        });
        builder.Services.AddRequestTimeouts(options => options.AddPolicy("control", new RequestTimeoutPolicy
        {
            Timeout = TimeSpan.FromSeconds(5),
            TimeoutStatusCode = StatusCodes.Status503ServiceUnavailable
        }));
    }

    private static string ControlConnection(IConfiguration configuration, IHostEnvironment environment)
    {
        NpgsqlConnectionStringBuilder control;
        NpgsqlConnectionStringBuilder identity;
        try
        {
            control = new(configuration.GetConnectionString("OperatorControl"));
            identity = new(configuration.GetConnectionString("OperatorIdentity"));
        }
        catch (ArgumentException)
        {
            throw new InvalidOperationException("Operatör envanteri bağlantı ayarları geçersiz.");
        }

        var platformInstance = configuration["Operator:PlatformInstanceId"];
        var localTest = environment.IsDevelopment() &&
            (System.Net.IPAddress.TryParse(control.Host, out var ip) && System.Net.IPAddress.IsLoopback(ip) ||
                control.Host == "db" && control.Port == 5432 && control.Database == "firma_randevu_mt_platform" &&
                identity.Host == "identity-db" && identity.Database == "firma_randevu_mt_operator" &&
                platformInstance == "firma-randevu-mt-platform" && configuration["Operator:InstanceId"] == "firma-randevu-mt-operator");
        if (string.IsNullOrWhiteSpace(control.Host) || control.Host.Contains(',') || string.IsNullOrWhiteSpace(control.Database) ||
            string.Equals(control.Database, identity.Database, StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(platformInstance) || platformInstance == configuration["Operator:InstanceId"] ||
            control.Username != OperatorControlDb.RuntimeRole ||
            control.Username == identity.Username || (!localTest && control.SslMode != SslMode.VerifyFull))
        {
            throw new InvalidOperationException("Operatör envanteri ayrı platform DB, kimlik, çalışma rolü ve doğrulanmış TLS gerektirir.");
        }

        control.Timeout = 5;
        control.CommandTimeout = 5;
        control.MaxPoolSize = 8;
        control.IncludeErrorDetail = false;
        if (!localTest) control["GSS Encryption Mode"] = "Disable";
        return control.ConnectionString;
    }

    internal static void MapOperatorControl(this WebApplication app, IPAddress? productionAddress)
    {
        var group = app.MapGroup("/api/control");
        group.RequireAuthorization("Operator").RequireRateLimiting("control")
            .WithRequestTimeout("control").AddEndpointFilter((context, next) => CheckDatabaseAsync(context, next, productionAddress))
            .AddEndpointFilter(OperatorSessions.FenceWriteAsync);
        group.MapGet("/servers", ListServersAsync);
        group.MapGet("/servers/{serverId:guid}/connection", ReadServerConnectionAsync);
        group.MapGet("/installations", (HttpRequest request, OperatorControlDb db, CancellationToken token) =>
            ListInstallationsAsync(request, db, productionAddress is not null, token));
        group.MapPost("/installations", CreateDraftAsync).Accepts<DraftInput>("application/json");
        if (productionAddress is not null)
        {
            OperatorOnboarding.Map(group);
            OperatorLifecycle.Map(group);
        }
    }

    private static async ValueTask<object?> CheckDatabaseAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next,
        IPAddress? productionAddress)
    {
        var http = context.HttpContext;
        if (HttpMethods.IsPost(http.Request.Method) &&
            !await http.RequestServices.GetRequiredService<IAntiforgery>().IsRequestValidAsync(http))
            return Invalid("Güvenlik doğrulaması başarısız.");

        var token = http.RequestAborted;
        try
        {
            var db = http.RequestServices.GetRequiredService<OperatorControlDb>();
            var instance = http.RequestServices.GetRequiredService<IConfiguration>()["Operator:PlatformInstanceId"];
            if (!await db.VerifyTargetAsync(instance, token, productionAddress))
                return Unavailable();

            return await next(context);
        }
        catch (DbUpdateException e) when (e.GetBaseException() is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } conflict)
        {
            return conflict.ConstraintName switch
            {
                OperatorControlDb.InstallationCodeIndex => Conflict("İşletme kodu zaten kayıtlı."),
                OperatorControlDb.InstallationDomainIndex => Conflict("Alan adı zaten kayıtlı."),
                OperatorControlDb.SubscriptionTargetIndex => Conflict("Abonelik hedefi zaten eşlenmiş."),
                "UX_Onboarding_RequestOperation" or "UX_Onboarding_InstallationRequest" => Conflict("Kurulum veya aktivasyon talebi zaten kayıtlı."),
                _ => Unavailable()
            };
        }
        catch (Exception e) when (e is NpgsqlException or TimeoutException or InvalidOperationException || e.InnerException is NpgsqlException)
        {
            return Unavailable();
        }
    }

    private static async Task<IResult> ListServersAsync(HttpRequest request, OperatorControlDb db, CancellationToken token)
    {
        if (!TryPage(request, out var page, out var pageSize)) return Invalid("Sayfa bilgisini kontrol edin.");
        var items = await db.Servers.OrderBy(row => row.Code).Skip((page - 1) * pageSize).Take(pageSize + 1)
            .Select(row => new ServerDto(row.Id, row.Code, row.DisplayName, row.CoolifyServerUuid,
                row.EnabledForProvisioning, row.CreatedAt, row.UpdatedAt, row.Version)).ToArrayAsync(token);
        return Page(items, page, pageSize);
    }

    private static async Task<IResult> ListInstallationsAsync(HttpRequest request, OperatorControlDb db, bool production, CancellationToken token)
    {
        if (!TryPage(request, out var page, out var pageSize)) return Invalid("Sayfa bilgisini kontrol edin.");
        var onboarding = production && await db.Database.SqlQueryRaw<bool>("""
            SELECT COALESCE(has_table_privilege(to_regclass('control."OnboardingHistory"'),'SELECT'), false) AS "Value"
            """).SingleAsync(token);
        var lifecycle = production && await OperatorLifecycle.AvailableAsync(db, token);
        var items = await db.Installations.OrderBy(row => row.Code).Skip((page - 1) * pageSize).Take(pageSize + 1)
            .Select(row => new InstallationDto(row.Id, row.Code, row.DisplayName, row.ServerId, row.Domain,
                onboarding && row.Status == "Provisioning" && row.ObservedSchemaVersion != null ? "ReadyForActivation" : row.Status,
                row.SubscriptionTargetId, row.CreatedAt, row.UpdatedAt, row.Version, row.RoutingMode, onboarding,
                lifecycle && row.RoutingMode == "CentralPath" && (row.Status == "Active" || row.Status == "Suspended"))).ToArrayAsync(token);
        return Page(items, page, pageSize);
    }

    private static async Task<IResult> ReadServerConnectionAsync(Guid serverId, HttpRequest request, OperatorControlDb db,
        CoolifyReadClient coolify, TimeProvider clock, CancellationToken token)
    {
        if (request.QueryString.HasValue) return Invalid("Sunucu bağlantı kontrolü sorgu parametresi kabul etmez.");
        var server = await db.Servers.AsNoTracking().Where(row => row.Id == serverId)
            .Select(row => new { row.ManagementReference, row.CoolifyServerUuid }).SingleOrDefaultAsync(token);
        await db.Database.CloseConnectionAsync();
        if (server is null) return Results.NotFound();

        var result = server.ManagementReference is null || server.CoolifyServerUuid is null
            ? new CoolifyConnection(CoolifyConnectionStatus.Unconfigured)
            : await coolify.ReadServerAsync(server.ManagementReference, server.CoolifyServerUuid, token);
        return Results.Ok(new { serverId, status = result.Status.ToString(), checkedAt = clock.GetUtcNow(), coolifyVersion = result.Snapshot?.Version });
    }

    private static async Task<IResult> CreateDraftAsync(HttpContext http, OperatorControlDb db,
        SubscriptionTargets targets, TimeProvider clock, CancellationToken token)
    {
        if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor)) return Results.Forbid();
        if (!http.Request.HasJsonContentType()) return Invalid("İşletme taslağını JSON olarak gönderin.");
        DraftInput? request;
        try { request = await http.Request.ReadFromJsonAsync<DraftInput>(token); }
        catch (Exception e) when (e is JsonException or InvalidOperationException { InnerException: ArgumentException })
        { return Invalid("İşletme taslağı alanlarını ve JSON kodlamasını kontrol edin."); }
        if (request is null) return Invalid("İşletme taslağı gerekli.");

        var code = request.Code?.Trim().ToLowerInvariant();
        var name = request.DisplayName?.Trim();
        var domain = request.Domain?.Trim().ToLowerInvariant();
        if (domain?.EndsWith('.') == true) domain = domain[..^1];
        if (code is null || !TenantSlug.IsValid(code) ||
            name is not { Length: >= 1 and <= 160 } || name.Any(char.IsControl) ||
            request.Domain is not null && (domain is not { Length: >= 1 and <= 253 } || !DomainPattern.IsMatch(domain) ||
                ReservedHosts.Contains(domain) || ReservedCodes.Contains(domain.Split('.', 2)[0])))
            return Invalid("İşletme kodunu, adını ve alan adını kontrol edin.");
        if (request.SubscriptionTargetId is { } targetId && (targetId.Length > 80 || targets.Find(targetId) is null))
            return Invalid("Abonelik hedefi yapılandırılmış olmalıdır.");
        if (request.ServerId == Guid.Empty || !await db.Servers.AnyAsync(row => row.Id == request.ServerId, token))
            return Invalid("Kayıtlı bir sunucu seçin.");

        var now = clock.GetUtcNow();
        var draft = new Installation
        {
            Id = Guid.NewGuid(),
            Code = code,
            DisplayName = name,
            ServerId = request.ServerId,
            Domain = domain,
            SubscriptionTargetId = request.SubscriptionTargetId,
            CreatedAt = now,
            UpdatedAt = now,
            Version = Guid.NewGuid()
        };
        db.Installations.Add(draft);
        db.OperationAuditLogs.Add(new OperationAudit
        {
            Id = Guid.NewGuid(),
            OperatorId = actor,
            InstallationId = draft.Id,
            OccurredAt = now,
            Operation = "InstallationDraftCreated",
            Outcome = "Succeeded",
            CorrelationId = Activity.Current?.TraceId.ToString() ?? http.TraceIdentifier
        });
        await db.SaveChangesAsync(token);
        return Results.Json(new InstallationDto(draft.Id, draft.Code, draft.DisplayName, draft.ServerId, draft.Domain, draft.Status,
            draft.SubscriptionTargetId, draft.CreatedAt, draft.UpdatedAt, draft.Version, draft.RoutingMode), statusCode: StatusCodes.Status201Created);
    }

    private static bool TryPage(HttpRequest request, out int page, out int pageSize)
    {
        page = 1;
        pageSize = 20;
        var query = request.Query;
        return (!query.TryGetValue("page", out var pageText) || int.TryParse(pageText, NumberStyles.None, CultureInfo.InvariantCulture, out page)) &&
            (!query.TryGetValue("pageSize", out var sizeText) || int.TryParse(sizeText, NumberStyles.None, CultureInfo.InvariantCulture, out pageSize)) &&
            page is >= 1 and <= 100_000 && pageSize is >= 1 and <= 50;
    }
    private static IResult Page<T>(T[] items, int page, int pageSize) =>
        Results.Ok(new { page, pageSize, hasMore = items.Length > pageSize, items = items.Take(pageSize) });
    private static IResult Invalid(string title) => Results.Problem(statusCode: 400, title: title);
    private static IResult Conflict(string title) => Results.Problem(statusCode: 409, title: title);
    private static IResult Unavailable() => Results.Problem(statusCode: 503, title: "Operatör envanteri şu anda doğrulanamadı.");
}
