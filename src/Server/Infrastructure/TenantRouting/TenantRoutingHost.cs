using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Server.Features.Identity;
using Server.Features.Scheduling;
using Server.Features.WhatsApp;

namespace Server.Infrastructure;

internal static class TenantRoutingHost
{
    private static readonly object ImmutableAsset = new();
    private static readonly Regex FingerprintedAsset = new(@"\Amt-static-[a-zA-Z0-9_-]+(?:\.[a-zA-Z0-9_-]+)*-[a-zA-Z0-9_-]{8}\.(js|css)\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private sealed record WebChunk(string File, string[]? Imports, string[]? Css);

    private static string BookingPreloads(IFileProvider web)
    {
        var manifest = web.GetFileInfo(".vite/manifest.json");
        if (!manifest.Exists) return "";
        try
        {
            using var stream = manifest.CreateReadStream();
            var chunks = JsonSerializer.Deserialize<Dictionary<string, WebChunk>>(stream, JsonSerializerOptions.Web);
            if (chunks is null) return "";
            var visited = new HashSet<string>(StringComparer.Ordinal) { "index.html" };
            var assets = new HashSet<string>(StringComparer.Ordinal);
            void Visit(string key)
            {
                if (key is null || !visited.Add(key) || !chunks.TryGetValue(key, out var chunk) || chunk is null) return;
                assets.Add(chunk.File);
                foreach (var css in chunk.Css ?? []) assets.Add(css);
                foreach (var dependency in chunk.Imports ?? []) Visit(dependency);
            }
            Visit("src/app/AppRouter.tsx");
            return string.Concat(assets.Where(path => path is not null && path.StartsWith("assets/", StringComparison.Ordinal) &&
                FingerprintedAsset.IsMatch(path["assets/".Length..])).Select(path => path.EndsWith(".css", StringComparison.Ordinal)
                    ? $"<link rel=\"preload\" as=\"style\" crossorigin href=\"/{path}\">"
                    : $"<link rel=\"modulepreload\" crossorigin href=\"/{path}\">"));
        }
        catch (Exception error) when (error is JsonException or IOException)
        {
            return "";
        }
    }

    internal static bool SelectTenantRouting(WebApplicationBuilder builder, string[] args)
    {
        var mode = builder.Configuration["TenantRouting:Mode"];
        if (CentralWhatsAppDispatch.Enabled(builder.Configuration) &&
            (!PublicBookingOtpEndpoints.IsRequired(builder.Environment, builder.Configuration) ||
             !builder.Configuration.GetValue<bool>(TenantPublicBookingEndpoints.ConfigurationKey) ||
             !builder.Configuration.GetValue<bool>(TenantWorkers.ConfigurationKey)))
            throw new InvalidOperationException("Merkezi WhatsApp yalnız açık rezervasyon ve worker içeren sentetik yerel profilde çalışır.");
        if (builder.Configuration.GetValue<bool>(PublicBookingOtpEndpoints.ConfigurationKey) &&
            (!PublicBookingOtpEndpoints.IsRequired(builder.Environment, builder.Configuration) ||
             !builder.Configuration.GetValue<bool>(TenantPublicBookingEndpoints.ConfigurationKey)))
            throw new InvalidOperationException("Yerel telefon doğrulaması açık sentetik rezervasyon gerektirir.");
        if (mode == ProductionRuntime.Mode || builder.Configuration.GetSection("MultiTenantProduction").Exists())
        {
            if (mode != ProductionRuntime.Mode || !builder.Environment.IsProduction() || args.Length != 0)
                throw new InvalidOperationException("MT production profili başka çalışma modunda kullanılamaz.");
            return true;
        }
        if (mode == TenantStaging.Mode || builder.Environment.IsStaging())
        {
            if (mode != TenantStaging.Mode || !builder.Environment.IsStaging() || args.Length != 0 ||
                !string.IsNullOrEmpty(builder.Configuration.GetConnectionString("AppDatabase")) ||
                builder.Configuration.GetSection("Kestrel:Endpoints").Exists() ||
                builder.Configuration.GetValue<bool>(TenantWorkers.ConfigurationKey) &&
                !builder.Configuration.GetValue<bool>(TenantPublicBookingEndpoints.ConfigurationKey))
                throw new InvalidOperationException("STG01 açık ve çelişkisiz Staging modu gerektirir.");
            return true;
        }
        if (builder.Configuration.GetValue<bool>(TenantPublicBookingEndpoints.ConfigurationKey) &&
            builder.Configuration["TenantRouting:Mode"] != "SyntheticManagement")
            throw new InvalidOperationException("MT05B rezervasyon seçeneği yalnız SyntheticManagement modunda çalışır.");
        if (builder.Configuration.GetValue<bool>(TenantWorkers.ConfigurationKey) &&
            (!builder.Environment.IsDevelopment() || builder.Configuration["TenantRouting:Mode"] != "SyntheticManagement" ||
             !builder.Configuration.GetValue<bool>(TenantPublicBookingEndpoints.ConfigurationKey)))
            throw new InvalidOperationException("MT05C yalnız Development SyntheticManagement ve açık rezervasyon ile çalışır.");
        return builder.Configuration["TenantRouting:Mode"] switch
        {
            "SingleTenant" => false,
            "Synthetic" or "SyntheticIdentity" or "SyntheticManagement" when builder.Environment.IsDevelopment() && args.Length == 0 &&
                string.IsNullOrEmpty(builder.Configuration.GetConnectionString("AppDatabase")) &&
                !builder.Configuration.GetSection("Kestrel:Endpoints").Exists() &&
                !string.Equals(Environment.GetEnvironmentVariable("ASPNETCORE_FORWARDEDHEADERS_ENABLED"), "true", StringComparison.OrdinalIgnoreCase) => true,
            _ => throw new InvalidOperationException("Geçerli ve çelişkisiz TenantRouting çalışma modu gerekli.")
        };
    }

    internal static string ProjectRoot(string contentRoot)
    {
        for (var root = new DirectoryInfo(contentRoot); root is not null; root = root.Parent)
            if (File.Exists(Path.Combine(root.FullName, "FirmaRandevu.slnx"))) return root.FullName;
        throw new InvalidOperationException("Yerel MT proje kökü bulunamadı.");
    }

    internal static TenantRoutingSettings LoadLocal(string contentRoot)
    {
        var local = Path.Combine(ProjectRoot(contentRoot), ".local");
        var mt = Path.Combine(local, "mt");
        var directory = Path.Combine(mt, "mt04a");
        var profile = Path.Combine(directory, "routing.json");
        if (new[] { local, mt, directory, profile }.Any(path =>
            (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0))
            throw new InvalidOperationException("MT04A profili başka bir konuma yönlendirilemez.");
        var settings = TenantRoutingSettings.Load(profile);
        if (settings.SyntheticWhatsApp is not null) ProvisionedTenantCredential.CheckPrivateDirectory(directory);
        settings.ProvisionedCredentialsDirectory = Path.Combine(mt, "mt07", "credentials");
        return settings;
    }

    internal static void Add(WebApplicationBuilder builder, TenantRoutingSettings settings, TenantDeployment? staging = null)
    {
        if (staging is null && !builder.Environment.IsDevelopment())
            throw new InvalidOperationException("MT04A yalnız Development ortamında çalışır.");
        TenantRoutingSettings.RejectInheritedPostgresSettings();
        if (builder.Configuration.GetValue<bool>(TenantPerformance.ConfigurationKey)) settings.Performance = new(true);
        settings.ManagementMode = staging is not null || builder.Configuration["TenantRouting:Mode"] == "SyntheticManagement";
        builder.WebHost.ConfigureKestrel(options =>
        {
            if (staging is null) options.Listen(IPAddress.Loopback, 0);
            else options.ListenAnyIP(8080);
        });
        builder.Services.AddSingleton(settings);
        builder.Services.AddSingleton<TenantPlatformConnections>();
        builder.Services.AddSingleton<TenantResolver>();
        if (CentralWhatsAppDispatch.Enabled(builder.Configuration))
        {
            builder.Services.AddSingleton<ICentralWhatsAppDatabase>(services => services.GetRequiredService<TenantResolver>());
            builder.Services.AddSingleton<CentralWhatsAppLedger>();
            builder.Services.AddSingleton<CentralWhatsAppDispatch>();
            builder.Services.AddSingleton<IBookingOtpTransport>(services => services.GetRequiredService<CentralWhatsAppDispatch>());
        }
        builder.Services.AddScoped<TenantRequest>();
        builder.Services.AddScoped(services => services.GetRequiredService<TenantRequest>().CreateDbContext());
        if (staging?.Production == true)
        {
            builder.Services.AddSingleton<AppointmentPendingWorker>();
            builder.Services.AddSingleton<OwnerResetDeliveryWorker>();
            builder.Services.AddHostedService<TenantWorkers>();
        }
        if (builder.Configuration.GetValue<bool>(TenantWorkers.ConfigurationKey))
        {
            if (staging?.Production == true || !settings.ManagementMode ||
                !builder.Configuration.GetValue<bool>(TenantPublicBookingEndpoints.ConfigurationKey))
                throw new InvalidOperationException("MT05C doğrulanmış sentetik yönetim ve rezervasyon gerektirir.");
            var delivery = new SyntheticWhatsAppAccounts(settings.SyntheticWhatsApp);
            builder.Services.AddSingleton(delivery);
            builder.Services.AddScoped(services => new WhatsAppOptions(builder.Configuration,
                services.GetRequiredService<TenantRequest>(), delivery));
            builder.Services.AddScoped<IWhatsAppCloudApi, SyntheticWhatsAppApi>();
            builder.Services.AddScoped(services => new WhatsAppReminders(services.GetRequiredService<WhatsAppOptions>(),
                services.GetRequiredService<IdentityBoundary>().Protection, services.GetRequiredService<IWhatsAppCloudApi>(),
                services.GetRequiredService<IServiceScopeFactory>(), services.GetRequiredService<TimeProvider>())
            {
                CentralDispatch = services.GetService<CentralWhatsAppDispatch>()
            });
            builder.Services.AddSingleton<AppointmentPendingWorker>();
            builder.Services.AddSingleton<OwnerResetDeliveryWorker>();
            builder.Services.AddHostedService<TenantWorkers>();
        }
    }

    internal static void Map(WebApplication app, bool tenantIdentity = false, bool tenantManagement = false, TenantDeployment? staging = null)
    {
        var publicBooking = app.Configuration.GetValue<bool>(TenantPublicBookingEndpoints.ConfigurationKey);
        var syntheticOtp = staging is null && PublicBookingOtpEndpoints.IsRequired(app.Environment, app.Configuration);
        if (syntheticOtp && (!publicBooking || app.Services.GetService<IBookingOtpTransport>() is null))
            throw new InvalidOperationException("Yerel telefon doğrulaması için sentetik taşıyıcı gerekli.");
        if (publicBooking && (!tenantIdentity || !tenantManagement || staging is null && !app.Environment.IsDevelopment()))
            throw new InvalidOperationException("MT05B rezervasyon seçeneği doğrulanmış sentetik mod gerektirir.");
        var performance = app.Services.GetRequiredService<TenantRoutingSettings>().Performance;
        if (performance != TenantPerformance.Disabled)
            app.Use(async (context, next) =>
            {
                using var timing = performance.Measure("http.total");
                await next(context);
            });
        app.UseExceptionHandler(error => error.Run(context =>
        {
            context.Response.StatusCode = 503;
            return Task.CompletedTask;
        }));
        if (staging is not null) app.UseStagingProxyPeer(staging.Proxy);
        app.UseTrustedReverseProxy();
        if (staging?.Production == true) ProductionRuntime.ObserveResponses(app);
        app.Use(async (context, next) =>
        {
            if (staging is not null) context.Items[typeof(TenantDeployment)] = staging;
            if (tenantIdentity)
            {
                context.Items[TenantRoutePath.IdentitySurface] = true;
                context.Response.OnStarting(() =>
                {
                    context.Response.Headers.CacheControl =
                        context.Items.ContainsKey(ImmutableAsset) && context.Response.StatusCode == 200 &&
                        !context.Response.Headers.ContainsKey("Set-Cookie")
                            ? "public, max-age=31536000, immutable" : "no-store";
                    context.Response.Headers["Referrer-Policy"] = "no-referrer";
                    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
                    context.Response.Headers.ContentSecurityPolicy =
                        "default-src 'self'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'";
                    return Task.CompletedTask;
                });
            }
            if (TenantRoutePath.Surface(context.Request) is null || !TenantRoutePath.IsCanonical(context.Request))
            {
                context.Response.StatusCode = 404;
                return;
            }
            await next(context);
        });
        app.UseRouting();
        if (tenantManagement) app.Use(TenantManagementEndpoints.RequireClassifiedEndpoint);
        if (tenantIdentity)
        {
            app.UseRateLimiter();
            app.Use(async (context, next) =>
            {
                if (context.GetEndpoint()?.Metadata.GetMetadata<TenantSurfaceMetadata>()?.Surface == TenantSurface.Panel &&
                    !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method) &&
                    !IsSameOrigin(context.Request, requireOrigin: staging?.Production == true))
                {
                    context.Response.StatusCode = 403;
                    return;
                }
                await next(context);
            });
        }
        app.Use(app.Services.GetRequiredService<TenantResolver>().UseAsync);
        if (tenantIdentity)
        {
            app.UseAuthentication();
            app.UseAuthorization();
            if (tenantManagement)
            {
                app.Use(TenantManagementEndpoints.RequireMutationProof);
                app.Use(Server.Features.Subscriptions.SubscriptionAccess.HandleAsync);
            }
            MapTenantIdentity(app, tenantManagement, publicBooking, staging, syntheticOtp);
        }
        var health = app.MapGroup("/health").WithMetadata(TenantManagementEndpoints.Common);
        health.MapGet("/live", () => Results.Ok());
        health.MapGet("/ready", async (HttpContext context, TenantResolver resolver) =>
        {
            var result = await resolver.ReadinessAsync(context);
            if (tenantIdentity && result is IStatusCodeHttpResult { StatusCode: 200 } &&
                LocalTenantProvisioning.Revision is { Length: 40 } revision)
                context.Response.Headers["X-Mt-Application-Revision"] = revision;
            return result;
        });
    }

    private static bool IsSameOrigin(HttpRequest request, bool requireOrigin)
    {
        if (request.Headers.TryGetValue("Sec-Fetch-Site", out var site) && site != "same-origin" && site != "none") return false;
        if (!request.Headers.TryGetValue("Origin", out var origins)) return !requireOrigin;
        return origins.Count == 1 && string.Equals(origins[0], $"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase);
    }

    private static void MapTenantIdentity(WebApplication app, bool tenantManagement, bool publicBooking, TenantDeployment? staging,
        bool syntheticOtp)
    {
        var web = app.Environment.WebRootFileProvider;
        var bookingPreloads = publicBooking ? BookingPreloads(web) : "";
        var workers = app.Configuration.GetValue<bool>(TenantWorkers.ConfigurationKey);
        var types = new FileExtensionContentTypeProvider();
        IResult Asset(string path, HttpContext? http = null)
        {
            var file = web.GetFileInfo(path);
            if (!file.Exists || !types.TryGetContentType(path, out var contentType)) return Results.NotFound();
            if (http is not null && FingerprintedAsset.IsMatch(file.Name)) http.Items[ImmutableAsset] = true;
            return Results.Stream(file.CreateReadStream(), contentType);
        }

        async Task<IResult> Document(HttpContext http, CancellationToken token)
        {
            if (!tenantManagement) return Asset("index.html");
            var file = web.GetFileInfo("index.html");
            if (!file.Exists) return Results.NotFound();
            using var reader = new StreamReader(file.CreateReadStream());
            var marker = publicBooking ? "data-mt-management data-mt05b" : "data-mt-management";
            if (workers) marker += " data-mt05c";
            var surface = http.GetEndpoint()?.Metadata.GetMetadata<TenantManagementEndpoints>();
            if (syntheticOtp && surface == TenantManagementEndpoints.BookingDocument) marker += " data-booking-otp";
            var ownerAccess = surface == TenantManagementEndpoints.OwnerAccess;
            if (ownerAccess) marker += " data-owner-access";
            var html = (await reader.ReadToEndAsync(token))
                .Replace("<div id=\"root\">", $"<div id=\"root\" {marker}>", StringComparison.Ordinal);
            if (ownerAccess) html = html.Replace("<head>", "<head><meta name=\"google\" content=\"notranslate\">", StringComparison.Ordinal);
            if (surface == TenantManagementEndpoints.BookingDocument && bookingPreloads.Length > 0)
                html = html.Replace("</head>", bookingPreloads + "</head>", StringComparison.Ordinal);
            return Results.Content(html, "text/html; charset=utf-8");
        }

        var panelHost = staging?.PanelHost ?? TenantRoutePath.PanelHost;
        var bookingHost = staging?.BookingHost ?? TenantRoutePath.BookingHost;
        var common = app.MapGroup("").RequireHost(panelHost).WithMetadata(TenantManagementEndpoints.Common);
        common.MapGet("/", Document);
        common.MapGet("/giris", Document);
        var assets = app.MapGroup("").RequireHost(publicBooking ? [panelHost, bookingHost] : [panelHost])
            .WithMetadata(TenantManagementEndpoints.Common);
        assets.MapGet("/favicon-32x32.png", () => Asset("favicon-32x32.png"));
        assets.MapGet("/assets/{name}", (string name, HttpContext http) => name.IndexOfAny(['/', '\\']) >= 0
            ? Results.NotFound() : Asset($"assets/{name}", http));
        var panel = app.MapTenantSurface(TenantSurface.Panel, staging);
        if (staging?.Production == true)
        {
            panel.MapGet("/hesap-kurulumu", Document).WithMetadata(TenantManagementEndpoints.OwnerAccess).AllowAnonymous();
            var ownerAccess = panel.MapGroup("/api/owner-access").WithMetadata(TenantManagementEndpoints.OwnerAccess)
                .AllowAnonymous();
            ProductionOwnerHandoff.Map(ownerAccess);
        }
        var documents = panel.MapGroup("").WithMetadata(TenantManagementEndpoints.Document);
        foreach (var path in new[] { "", "/giris", "/parola-yenile", "/parola-yenile/kod", "/calisan/parola-yenile",
            "/calisan/davet-kabul", "/eposta-dogrula" })
            documents.MapGet(path, Document);
        if (tenantManagement)
        {
            documents.MapGet("/yonetim", Document);
            documents.MapGet("/yonetim/{**page}", Document);
            var product = panel.MapGroup("").WithMetadata(TenantManagementEndpoints.Product).RequireAuthorization();
            TenantManagementEndpoints.Map(product, publicBooking, workers);
            product.MapAuthEndpoints(tenantMode: true);
        }
        else panel.MapAuthEndpoints(tenantMode: true);
        if (publicBooking)
        {
            var booking = app.MapTenantSurface(TenantSurface.Booking, staging);
            var pages = booking.MapGroup("").WithMetadata(TenantManagementEndpoints.BookingDocument).AllowAnonymous();
            pages.MapGet("", Document);
            pages.MapGet("/sonuc/{id:guid}", Document);
            if (syntheticOtp) pages.MapGet("/randevularim", Document);
            if (workers)
            {
                pages.MapGet("/hatirlatma/{id:guid}", Document);
                var callbacks = app.MapGroup("").RequireHost(bookingHost).WithMetadata(TenantManagementEndpoints.Common);
                callbacks.MapSyntheticWhatsAppWebhook();
                if (CentralWhatsAppDispatch.Enabled(app.Configuration)) callbacks.MapCentralWhatsAppWebhook();
            }
            TenantPublicBookingEndpoints.Map(booking, workers, syntheticOtp);
        }
    }
}
