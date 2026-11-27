using System.Net;

namespace Server.Infrastructure;

internal static class TenantRoutingHost
{
    internal static bool SelectSynthetic(WebApplicationBuilder builder, string[] args)
    {
        return builder.Configuration["TenantRouting:Mode"] switch
        {
            "SingleTenant" => false,
            "Synthetic" when builder.Environment.IsDevelopment() && args.Length == 0 &&
                string.IsNullOrEmpty(builder.Configuration.GetConnectionString("AppDatabase")) &&
                !builder.Configuration.GetSection("Kestrel:Endpoints").Exists() &&
                !string.Equals(Environment.GetEnvironmentVariable("ASPNETCORE_FORWARDEDHEADERS_ENABLED"), "true", StringComparison.OrdinalIgnoreCase) => true,
            _ => throw new InvalidOperationException("Geçerli ve çelişkisiz TenantRouting çalışma modu gerekli.")
        };
    }

    internal static TenantRoutingSettings LoadLocal(string contentRoot)
    {
        for (var root = new DirectoryInfo(contentRoot); root is not null; root = root.Parent)
        {
            if (!File.Exists(Path.Combine(root.FullName, "FirmaRandevu.slnx"))) continue;
            var local = Path.Combine(root.FullName, ".local");
            var mt = Path.Combine(local, "mt");
            var directory = Path.Combine(mt, "mt04a");
            var profile = Path.Combine(directory, "routing.json");
            if (new[] { local, mt, directory, profile }.Any(path =>
                (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0))
                throw new InvalidOperationException("MT04A profili başka bir konuma yönlendirilemez.");
            return TenantRoutingSettings.Load(profile);
        }
        throw new InvalidOperationException("MT04A yerel proje profili gerekli.");
    }

    internal static void Add(WebApplicationBuilder builder, TenantRoutingSettings settings)
    {
        if (!builder.Environment.IsDevelopment()) throw new InvalidOperationException("MT04A yalnız Development ortamında çalışır.");
        TenantRoutingSettings.RejectInheritedPostgresSettings();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Services.AddSingleton(settings);
        builder.Services.AddSingleton<TenantResolver>();
        builder.Services.AddScoped<TenantRequest>();
        builder.Services.AddScoped(services => services.GetRequiredService<TenantRequest>().CreateDbContext());
    }

    internal static void Map(WebApplication app)
    {
        app.UseExceptionHandler(error => error.Run(context =>
        {
            context.Response.StatusCode = 503;
            return Task.CompletedTask;
        }));
        app.UseTrustedReverseProxy();
        app.Use(async (context, next) =>
        {
            if (TenantRoutePath.Surface(context.Request) is null || !TenantRoutePath.IsCanonical(context.Request))
            {
                context.Response.StatusCode = 404;
                return;
            }
            await next(context);
        });
        app.UseRouting();
        app.Use(app.Services.GetRequiredService<TenantResolver>().UseAsync);
        app.MapGet("/health/live", () => Results.Ok());
        app.MapGet("/health/ready", (HttpContext context, TenantResolver resolver) => resolver.ReadinessAsync(context));
    }
}
