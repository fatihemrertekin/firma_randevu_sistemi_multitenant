using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Server.Infrastructure;
using SubscriptionOperator.Control;

namespace SubscriptionOperator;

public sealed class OperatorProgram
{
    public static async Task Main(string[] args)
    {
        if (args is ["recover-operator", ..])
        {
            Environment.ExitCode = await OperatorManualRecovery.RunAsync(args);
            return;
        }
        var app = Build(args);
        if (args is ["initialize-operator"])
        {
            try { Environment.ExitCode = await InitializeAsync(app.Services); }
            catch (Exception e) when (e is Npgsql.NpgsqlException or DbUpdateException or OperationCanceledException or InvalidOperationException { InnerException: Npgsql.NpgsqlException })
            {
                Console.Error.WriteLine("Operatör kurulum sonucu doğrulanamadı. Mevcut hesap ve kayıtları kontrol etmeden tekrar kurulum yapmayın.");
                Environment.ExitCode = 1;
            }
            return;
        }
        await app.RunAsync();
    }

    public static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        var staging = OperatorStaging.Configure(builder, args);
        builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 16 * 1024);
        var allowedHosts = builder.Configuration["AllowedHosts"];
        if (!builder.Environment.IsDevelopment() && (string.IsNullOrWhiteSpace(allowedHosts) || allowedHosts.Contains('*')))
            throw new InvalidOperationException("Operatör uygulaması için açık Host allowlist gerekli.");
        var proxy = builder.Configuration["Operator:TrustedProxy"];
        if (!string.IsNullOrWhiteSpace(proxy))
        {
            if (!IPAddress.TryParse(proxy, out var address)) throw new InvalidOperationException("Güvenilen proxy IP adresi geçersiz.");
            builder.Services.Configure<ForwardedHeadersOptions>(o =>
            {
                o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                o.KnownIPNetworks.Clear(); o.KnownProxies.Clear(); o.KnownProxies.Add(address); o.ForwardLimit = 1;
            });
        }
        builder.AddOperatorIdentity(staging);
        builder.AddOperatorControl();
        builder.Services.AddProblemDetails();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<SubscriptionTargets>();
        if (staging?.Production == true)
        {
            builder.Services.AddSingleton(staging);
            builder.Services.AddScoped<ProductionSubscriptionTargets>();
        }
        if (staging is null)
            builder.Services.AddSingleton(s => s.GetRequiredService<SubscriptionTargets>().Single ?? throw new InvalidOperationException("Açık firma seçimi gerekli."));
        builder.Services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = 429;
            o.OnRejected = (c, _) =>
            {
                if (c.Lease.TryGetMetadata(MetadataName.RetryAfter, out var delay)) c.HttpContext.Response.Headers.RetryAfter = Math.Ceiling(delay.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                return ValueTask.CompletedTask;
            };
            foreach (var policy in new[] { "auth", "ledger", "control" }) o.AddPolicy(policy, c => RateLimitPartition.GetFixedWindowLimiter(
                c.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions { PermitLimit = policy == "auth" ? 30 : 60, Window = TimeSpan.FromMinutes(1) }));
        });
        var app = builder.Build();
        if (args is ["initialize-operator"]) return app;
        var controlEnabled = !string.IsNullOrWhiteSpace(app.Configuration.GetConnectionString("OperatorControl"));
        var targets = app.Services.GetRequiredService<SubscriptionTargets>();
        if (staging is not null)
        {
            app.UseStagingProxyPeer(staging.Proxy);
            app.UseTrustedReverseProxy();
        }
        if (staging?.Production == true)
            app.Use(async (context, next) =>
            {
                var request = context.Request;
                var origin = request.Headers.Origin;
                if (!string.Equals(request.Host.Value, ProductionRuntime.OperatorHost, StringComparison.OrdinalIgnoreCase) ||
                    !HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method) &&
                    (origin.Count != 1 || origin[0] != $"https://{ProductionRuntime.OperatorHost}"))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
                await next(context);
            });
        if (!string.IsNullOrWhiteSpace(proxy)) app.UseForwardedHeaders();
        app.UseExceptionHandler();
        if (staging?.Production == true) ProductionRuntime.ObserveResponses(app);
        app.Use(async (c, next) =>
        {
            if (!app.Environment.IsDevelopment() && !c.Request.IsHttps && !c.Request.Path.StartsWithSegments("/health")) { c.Response.StatusCode = 400; return; }
            c.Response.Headers.CacheControl = "no-store";
            c.Response.Headers["Referrer-Policy"] = "no-referrer";
            c.Response.Headers["X-Content-Type-Options"] = "nosniff";
            c.Response.Headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self'; font-src 'self'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
            await next(c);
        });
        app.Use(async (c, next) =>
        {
            if (c.Request.Path.StartsWithSegments("/api"))
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(c.RequestAborted); timeout.CancelAfter(TimeSpan.FromSeconds(5));
                try
                {
                    var identity = c.RequestServices.GetRequiredService<OperatorIdentityDb>();
                    if (await DatabaseInstance.ReadAsync(identity, "app.operator_identity", timeout.Token) != app.Configuration["Operator:InstanceId"] ||
                        staging?.Production == true && !await OperatorIdentity.VerifyProductionRoleAsync(identity,
                            app.Configuration["MultiTenantProduction:IdentityAddress"], timeout.Token))
                    { c.Response.StatusCode = 503; return; }
                }
                catch (Exception e) when (e is Npgsql.NpgsqlException or TimeoutException or InvalidOperationException { InnerException: Npgsql.NpgsqlException } || e is OperationCanceledException && !c.RequestAborted.IsCancellationRequested)
                { c.Response.StatusCode = 503; return; }
            }
            await next(c);
        });
        app.UseRouting();
        if (controlEnabled) app.UseRequestTimeouts();
        app.UseRateLimiter(); app.UseAuthentication(); app.UseAuthorization();
        app.MapOperatorIdentity();
        if (staging is null || staging.Production)
        {
            app.MapSubscriptionLedger(staging?.Production != true);
            targets.MapEndpoints(app);
        }
        if (controlEnabled) app.MapOperatorControl(staging?.ProductionPlatformAddress);
        app.MapGet("/health/live", () => Results.Ok());
        app.MapGet("/health/ready", async (HttpContext http, OperatorIdentityDb identity, CancellationToken token) =>
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                if (!await identity.Database.CanConnectAsync(timeout.Token) ||
                    await DatabaseInstance.ReadAsync(identity, "app.operator_identity", timeout.Token) != app.Configuration["Operator:InstanceId"] ||
                    staging?.Production == true && !await OperatorIdentity.VerifyProductionRoleAsync(identity,
                        app.Configuration["MultiTenantProduction:IdentityAddress"], timeout.Token) ||
                    !await identity.Database.SqlQueryRaw<bool>("""
                        SELECT (to_regclass('public."AspNetUsers"') IS NOT NULL AND
                                to_regclass('public."AspNetUserTokens"') IS NOT NULL) AS "Value"
                        """).SingleAsync(timeout.Token)) return Results.StatusCode(503);
                // Çok firmada bir hedefin kesintisi merkez panelin tamamını sağlıksız yapmaz.
                if (targets.Single is { } target) { await using var connection = await target.OpenAsync(timeout.Token); }
                if (controlEnabled)
                {
                    var control = http.RequestServices.GetRequiredService<OperatorControlDb>();
                    if (!await control.IsReadyAsync(app.Configuration["Operator:PlatformInstanceId"], timeout.Token,
                            staging?.ProductionPlatformAddress))
                        return Results.StatusCode(503);
                }
                return Results.Ok();
            }
            catch (Exception e) when (e is Npgsql.NpgsqlException or InvalidOperationException or OperationCanceledException or TimeoutException) { return Results.StatusCode(503); }
        });
        app.MapFallback("/api/{**path}", () => Results.NotFound());
        app.UseDefaultFiles(); app.UseStaticFiles(); app.MapFallbackToFile("operator.html");
        return app;
    }

    public static async Task<int> InitializeAsync(IServiceProvider services)
    {
        var email = Environment.GetEnvironmentVariable("OPERATOR_BOOTSTRAP_EMAIL");
        var password = Environment.GetEnvironmentVariable("OPERATOR_BOOTSTRAP_PASSWORD");
        if (email is null || email.Length > 254 || !new EmailAddressAttribute().IsValid(email) || string.IsNullOrEmpty(password)) return 1;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperatorIdentityDb>();
        // Ayrı ve boş kimlik DB'si; firma şeması bu komutla oluşturulamaz/değiştirilemez.
        var config = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        if (await DatabaseInstance.ReadAsync(db, "app.operator_identity", timeout.Token) != config["Operator:InstanceId"]) return 1;
        var tables = await db.Database.SqlQueryRaw<string>("SELECT tablename AS \"Value\" FROM pg_tables WHERE schemaname='public'").ToArrayAsync(timeout.Token);
        string[] identityTables = ["AspNetUsers", "AspNetRoles", "AspNetRoleClaims", "AspNetUserClaims", "AspNetUserLogins", "AspNetUserRoles", "AspNetUserTokens"];
        if (tables.Length != 0 && !tables.Order().SequenceEqual(identityTables.Order())) return 1;
        await db.Database.EnsureCreatedAsync(timeout.Token);
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, timeout.Token);
        if (await db.Users.AnyAsync(timeout.Token)) return 1;
        var users = scope.ServiceProvider.GetRequiredService<UserManager<OperatorUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var role = await roles.CreateAsync(new IdentityRole<Guid>("Operator"));
        var user = new OperatorUser { UserName = email.Trim(), Email = email.Trim(), EmailConfirmed = true };
        if (!role.Succeeded || !(await users.CreateAsync(user, password)).Succeeded || !(await users.AddToRoleAsync(user, "Operator")).Succeeded) return 1;
        await transaction.CommitAsync(timeout.Token); return 0;
    }
}
