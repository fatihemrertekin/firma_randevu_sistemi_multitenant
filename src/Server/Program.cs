using Microsoft.EntityFrameworkCore;
using Npgsql;
using Server.Features.Business;
using Server.Features.Audit;
using Server.Features.Identity;
using Server.Features.Staff;
using Server.Features.Services;
using Server.Features.Scheduling;
using Server.Features.Subscriptions;
using Server.Infrastructure;
using Server.Features.WhatsApp;

if (args is ["mt07-package"] or ["mt07-prepare"] or ["mt08b-package"] or ["stg01-package"] or ["stg01-upgrade-package"] or ["stg01-owner"] or ["mt09b-owner"] or ["mt12c-package"])
{
    Environment.ExitCode = await LocalTenantProvisioning.RunAsync(args[0]);
    return;
}

var builder = WebApplication.CreateBuilder(args);
var deployment = builder.Configuration["TenantRouting:Mode"] switch
{
    TenantStaging.Mode => TenantStaging.Load(builder),
    ProductionRuntime.Mode => TenantDeployment.LoadProduction(builder, args),
    _ => null
};
builder.AddTrustedReverseProxy();
if (TenantRoutingHost.SelectTenantRouting(builder, args))
{
    var settings = deployment?.Routing ?? TenantRoutingHost.LoadLocal(builder.Environment.ContentRootPath);
    var tenantManagement = deployment is not null || builder.Configuration["TenantRouting:Mode"] == "SyntheticManagement";
    var tenantIdentity = tenantManagement || builder.Configuration["TenantRouting:Mode"] == "SyntheticIdentity";
    TenantRoutingHost.Add(builder, settings, deployment);
    if (tenantIdentity)
    {
        if (deployment is null) builder.Configuration["AllowedHosts"] = $"{TenantRoutePath.PanelHost};{TenantRoutePath.BookingHost}";
        builder.AddTenantApplicationIdentity(settings, deployment?.KeysRoot ?? Path.Combine(
            TenantRoutingHost.ProjectRoot(builder.Environment.ContentRootPath), ".local", "mt", "mt04b", "keys"), deployment);
    }
    var tenantApp = builder.Build();
    TenantRoutingHost.Map(tenantApp, tenantIdentity, tenantManagement, deployment);
    await tenantApp.RunAsync();
    return;
}

builder.Services.AddDbContext<AppDbContext>((services, options) =>
    options.UseNpgsql(services.GetRequiredService<IConfiguration>()
        .GetConnectionString("AppDatabase")));
builder.Services.AddProblemDetails();

builder.AddApplicationIdentity();
builder.Services.AddSingleton<WhatsAppOptions>();
builder.Services.AddHttpClient<IWhatsAppCloudApi, MetaWhatsAppCloudApi>(client => client.Timeout = TimeSpan.FromSeconds(10))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    .RemoveAllLoggers();
builder.Services.AddSingleton<WhatsAppReminders>();
builder.Services.AddHostedService<AppointmentPendingWorker>();
builder.Services.AddHostedService<AppointmentReminderWorker>();

var app = builder.Build();
string[] requiredMigrations;
using (var scope = app.Services.CreateScope())
    requiredMigrations = scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.GetMigrations().ToArray();
var revisionFile = Path.Combine(AppContext.BaseDirectory, "release-revision");
var releaseRevision = File.Exists(revisionFile) ? File.ReadAllText(revisionFile) : null;
// İstekler ve teslim işçisi başlamadan son yapılandırmayı doğrula.
_ = app.Services.GetRequiredService<IOwnerEmailVerificationDelivery>();
_ = app.Services.GetRequiredService<OwnerSelfServiceResetFlow>();
if (await app.TryRunIdentityCommandAsync(args))
{
    return;
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler();
}
app.UseTrustedReverseProxy();
app.UseRouting();
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api/public-booking") ||
        context.Request.Path.StartsWithSegments("/api/whatsapp-reminders") ||
        context.Request.Path.StartsWithSegments("/hatirlatma") ||
        context.Request.Path.StartsWithSegments("/randevu"))
        context.Response.OnStarting(() =>
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            return Task.CompletedTask;
        });
    await next(context);
});
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.Use(SubscriptionAccess.HandleAsync);
app.MapAuthEndpoints();
app.MapBusinessProfileEndpoints();
app.MapBusinessHoursEndpoints();
app.MapAuditLogEndpoints();
app.MapStaffMemberEndpoints();
app.MapServiceDefinitionEndpoints();
app.MapAppointmentEndpoints();
app.MapBookingPolicyEndpoints();
app.MapSubscriptionEndpoints();
app.MapPublicBookingEndpoints();
app.MapPublicAppointmentEndpoints();
app.MapPublicAppointmentAccessEndpoints();
app.MapWhatsAppEndpoints();

app.MapGet("/health/live", () => Results.Ok(new { status = "ok" }));

app.MapGet("/health/ready", async (HttpContext context) =>
{
    context.Response.Headers.CacheControl = "no-store";
    var connectionString = app.Configuration.GetConnectionString("AppDatabase");
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
    timeout.CancelAfter(TimeSpan.FromSeconds(3));

    try
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(timeout.Token);
        // Havuzun ertelenmiş reset yanıtı da takılabilir; komut süresi ayrıca sınırlı olmalı.
        await using var command = new NpgsqlCommand(
            """
            SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId" COLLATE "C";
            SELECT split_part(setting, '=', 1), split_part(setting, '=', 2) FROM pg_db_role_setting,
              LATERAL unnest(setconfig) AS setting
            WHERE setdatabase = (SELECT oid FROM pg_database WHERE datname = current_database())
              AND setrole = 0 AND split_part(setting, '=', 1) IN ('app.release_instance', 'app.release_compatibility');
            """,
            connection)
        {
            CommandTimeout = 3
        };
        await using var reader = await command.ExecuteReaderAsync(timeout.Token);
        var applied = new List<string>();
        while (await reader.ReadAsync(timeout.Token))
            applied.Add(reader.GetString(0));
        if (!applied.Take(requiredMigrations.Length).SequenceEqual(requiredMigrations, StringComparer.Ordinal))
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        var expectedInstance = app.Configuration["Release:Instance"];
        await reader.NextResultAsync(timeout.Token);
        var settings = new Dictionary<string, string>(StringComparer.Ordinal);
        while (await reader.ReadAsync(timeout.Token))
            settings.Add(reader.GetString(0), reader.GetString(1));
        var instance = settings.GetValueOrDefault("app.release_instance");
        if (!string.IsNullOrEmpty(expectedInstance) && !string.Equals(instance, expectedInstance, StringComparison.Ordinal))
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        // The release transaction explicitly records the reviewed rolling-upgrade edge.
        if (applied.Count > requiredMigrations.Length &&
            (applied.Count != requiredMigrations.Length + 1 ||
                settings.GetValueOrDefault("app.release_compatibility") != $"{requiredMigrations.LastOrDefault()}:{applied.LastOrDefault()}"))
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        return Results.Ok(new
        {
            status = "ready",
            revision = releaseRevision,
            migration = applied.LastOrDefault(),
            instance = expectedInstance
        });
    }
    catch (Exception exception) when (
        exception is NpgsqlException or TimeoutException ||
        exception is OperationCanceledException && !context.RequestAborted.IsCancellationRequested)
    {
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
});

app.UseDefaultFiles();
app.UseStaticFiles();
// Kaldırılmış/bilinmeyen API uçları SPA sayfasıyla başarılı görünmemeli.
app.MapFallback("/api/{**path}", () => Results.NotFound());
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program { }
