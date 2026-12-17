using System.Security.Claims;
using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Server.Features.Scheduling;
using Server.Infrastructure;

namespace Server.Features.Identity;

public static class IdentityStartupExtensions
{
    public static void AddApplicationIdentity(this WebApplicationBuilder builder)
    {
        ConfigureDataProtection(builder);
        var secureCookie = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
        AddIdentityServices(builder, tenantMode: false);
        AddResetDeliveryServices(builder);
        ConfigureCookies(builder, secureCookie, tenantMode: false);
        ConfigureAccessProtection(builder, secureCookie, tenantMode: false);
    }

    internal static void AddTenantApplicationIdentity(this WebApplicationBuilder builder, TenantRoutingSettings settings,
        string keysRoot, TenantDeployment? staging = null)
    {
        if (staging is null && (!builder.Environment.IsDevelopment() ||
            builder.Configuration["TenantRouting:Mode"] is not ("SyntheticIdentity" or "SyntheticManagement")))
            throw new InvalidOperationException("MT04B yalnız açık Development sentetik modunda çalışır.");
        var protection = builder.Services.AddDataProtection()
            .PersistKeysToFileSystem(TenantIdentityKeys.PrivateDirectory(keysRoot, "panel"));
        TenantIdentityKeys.ConfigureRing(protection, "FirmaRandevu.MT04B.Panel.Csrf", staging?.Certificate);
        builder.Services.AddSingleton(new TenantIdentityKeys(keysRoot, settings.Credentials.Values.Select(c => c.TenantId),
            provisioned: settings.ProvisionedCredentialsDirectory is not null, certificate: staging?.Certificate));
        if (builder.Configuration.GetValue<bool>(TenantPublicBookingEndpoints.ConfigurationKey))
        {
            var quotaDirectory = staging?.Production == true ? ProductionRuntime.ConfigurationRoot : keysRoot;
            builder.Services.AddSingleton(_ => PublicBookingQuotaKeys.Load(quotaDirectory, requireExisting: staging?.Production == true));
        }
        AddIdentityServices(builder, tenantMode: true);
        builder.Services.AddScoped<TenantSessions>();
        var ownerEmail = TenantOwnerEmailOptions.Load(builder.Configuration, staging?.Production == true);
        if (ownerEmail is not null)
        {
            builder.Services.AddTenantOwnerSmtp(ownerEmail);
        }
        else if (builder.Configuration.GetValue<bool>(TenantWorkers.ConfigurationKey))
        {
            if (staging is not null) builder.Services.AddSingleton(staging);
            builder.Services.AddSingleton<SyntheticIdentityEmailTransport>();
            builder.Services.AddSingleton<IIdentityEmailTransport>(sp => sp.GetRequiredService<SyntheticIdentityEmailTransport>());
            builder.Services.AddScoped<SyntheticOwnerEmailDelivery>();
            builder.Services.AddScoped<IOwnerEmailVerificationDelivery>(sp => sp.GetRequiredService<SyntheticOwnerEmailDelivery>());
            builder.Services.AddScoped<IOwnerPasswordResetDelivery>(sp => sp.GetRequiredService<SyntheticOwnerEmailDelivery>());
        }
        else
        {
            builder.Services.AddSingleton<DisabledTenantDelivery>();
            builder.Services.AddSingleton<IOwnerEmailVerificationDelivery>(sp => sp.GetRequiredService<DisabledTenantDelivery>());
            builder.Services.AddSingleton<IOwnerPasswordResetDelivery>(sp => sp.GetRequiredService<DisabledTenantDelivery>());
        }
        builder.Services.AddSingleton<Microsoft.AspNetCore.Antiforgery.IAntiforgeryAdditionalDataProvider, TenantAntiforgery>();
        AddResetFlow(builder, tenantMode: true);
        var secureCookie = staging is null ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        ConfigureCookies(builder, secureCookie, tenantMode: true);
        ConfigureAccessProtection(builder, secureCookie, tenantMode: true);
    }

    private static void ConfigureDataProtection(WebApplicationBuilder builder)
    {
        var instanceId = builder.Configuration["Auth:InstanceId"];
        var keysDirectory = builder.Configuration["Auth:KeysDirectory"];
        if (builder.Environment.IsDevelopment())
        {
            instanceId ??= "firma-randevu-development";
            keysDirectory ??= Path.Combine(builder.Environment.ContentRootPath, ".local", "keys");
        }
        if (string.IsNullOrWhiteSpace(instanceId) || string.IsNullOrWhiteSpace(keysDirectory))
        {
            throw new InvalidOperationException("Auth:InstanceId ve Auth:KeysDirectory gerekli.");
        }
        Directory.CreateDirectory(keysDirectory);
        builder.Services.AddDataProtection()
            .SetApplicationName(instanceId)
            .PersistKeysToFileSystem(new DirectoryInfo(keysDirectory));
    }

    private static void AddIdentityServices(WebApplicationBuilder builder, bool tenantMode)
    {
        builder.Services.AddScoped<IdentityBoundary>();
        var identity = builder.Services.AddIdentity<AppUser, IdentityRole<Guid>>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.SignIn.RequireConfirmedEmail = true;
                options.SignIn.RequireConfirmedAccount = true;
                options.Password.RequiredLength = 12;
                options.Password.RequireDigit = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireNonAlphanumeric = true;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.AllowedForNewUsers = true;
                options.Tokens.PasswordResetTokenProvider = "OwnerPasswordReset";
            })
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders()
            .AddUserConfirmation<ActiveUserConfirmation>()
            .AddTokenProvider<OwnerPasswordResetTokenProvider>("OwnerPasswordReset");
        if (tenantMode) identity.AddTokenProvider<TenantDefaultTokenProvider>(TokenOptions.DefaultProvider);
        builder.Services.AddScoped<ISecurityStampValidator, ActiveSecurityStampValidator>();
    }

    internal static void AddTenantIdentityStores(this WebApplicationBuilder builder)
    {
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        AddIdentityServices(builder, tenantMode: false);
    }

    internal static void AddTenantOwnerSmtp(this IServiceCollection services, TenantOwnerEmailOptions ownerEmail)
    {
        services.AddSingleton(ownerEmail);
        services.AddSingleton(ownerEmail.Smtp);
        services.AddSingleton<IIdentityEmailTransport>(sp => new SmtpIdentityEmailTransport(ownerEmail.Smtp,
            sp.GetRequiredService<ILogger<SmtpIdentityEmailTransport>>(), SmtpIdentityEmailTransport.ProductionSocket));
        services.AddScoped<TenantOwnerEmailDelivery>();
        services.AddScoped<IOwnerEmailVerificationDelivery>(scope => scope.GetRequiredService<TenantOwnerEmailDelivery>());
        services.AddScoped<IOwnerPasswordResetDelivery>(scope => scope.GetRequiredService<TenantOwnerEmailDelivery>());
    }

    private static void AddResetDeliveryServices(WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton<IdentityEmailOptions>();
        builder.Services.AddSingleton<IIdentityEmailTransport, SmtpIdentityEmailTransport>();
        builder.Services.AddSingleton<SmtpOwnerEmailDelivery>();
        builder.Services.AddSingleton<LocalOwnerEmailVerificationDelivery>();
        builder.Services.AddSingleton<IOwnerEmailVerificationDelivery>(services =>
            (services.GetRequiredService<IConfiguration>()["IdentityEmail:Mode"] ?? "Local") switch
            {
                "Smtp" => services.GetRequiredService<SmtpOwnerEmailDelivery>(),
                "Local" => services.GetRequiredService<LocalOwnerEmailVerificationDelivery>(),
                _ => throw new InvalidOperationException("Kimlik e-postası teslim modu geçersiz.")
            });
        builder.Services.AddSingleton<IOwnerPasswordResetDelivery>(services =>
            (IOwnerPasswordResetDelivery)services.GetRequiredService<IOwnerEmailVerificationDelivery>());
        AddResetFlow(builder, tenantMode: false);
        builder.Services.AddHostedService<OwnerResetDeliveryWorker>();
    }

    private static void AddResetFlow(WebApplicationBuilder builder, bool tenantMode)
    {
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<OwnerSelfServiceResetFlow>();
        if (tenantMode)
            builder.Services.AddSingleton(PartitionedRateLimiter.Create<(Guid, Guid, string), (Guid, Guid, string)>(key =>
                RateLimitPartition.GetFixedWindowLimiter(key, _ => AccountLimit())));
        else
            builder.Services.AddSingleton(PartitionedRateLimiter.Create<Guid, Guid>(id =>
                RateLimitPartition.GetFixedWindowLimiter(id, _ => AccountLimit())));
    }

    private static FixedWindowRateLimiterOptions AccountLimit() => new() { PermitLimit = 10, Window = TimeSpan.FromMinutes(5) };

    private static string DevelopmentCookieName(WebApplicationBuilder builder, string name)
    {
        var instance = builder.Configuration["Auth:InstanceId"];
        return instance?.StartsWith("firma-randevu-mt-", StringComparison.Ordinal) == true ? $"{name}.{instance}" : name;
    }

    private static void ConfigureCookies(WebApplicationBuilder builder, CookieSecurePolicy secureCookie, bool tenantMode)
    {
        builder.Services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = tenantMode ? "FirmaRandevu.MT04B.App" : builder.Environment.IsDevelopment()
                ? DevelopmentCookieName(builder, "FirmaRandevu.Dev")
                : "__Host-FirmaRandevu";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = secureCookie;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.Path = "/";
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = false;
            options.Events.OnSigningIn = async context =>
            {
                if (context.HttpContext.Items[MfaEndpoints.PersistentRecoveryLogin] is true)
                    context.Properties.IsPersistent = true;
                if (context.Properties.IsPersistent && context.Properties.IssuedUtc is { } issuedUtc)
                    context.Properties.ExpiresUtc = issuedUtc.AddHours(12);
                if (tenantMode)
                {
                    TenantIdentitySession.Stamp(context);
                    await context.HttpContext.RequestServices.GetRequiredService<TenantSessions>().IssueAsync(context, challenge: false);
                }
            };
            options.Events.OnValidatePrincipal = async context =>
            {
                if (tenantMode && !await context.HttpContext.RequestServices.GetRequiredService<TenantSessions>()
                    .ValidateAsync(context.HttpContext, context.Principal, challenge: false))
                {
                    context.RejectPrincipal();
                    return;
                }
                await SecurityStampValidator.ValidatePrincipalAsync(context);
                // Identity'nin hesap kontrolü sabit oturum süresini uzatmamalı.
                context.ShouldRenew = false;
            };
            options.Events.OnRedirectToLogin = context =>
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            };
        });
        builder.Services.Configure<CookieAuthenticationOptions>(IdentityConstants.TwoFactorUserIdScheme, options =>
        {
            options.Cookie.Name = tenantMode ? "FirmaRandevu.MT04B.Mfa" : builder.Environment.IsDevelopment()
                ? DevelopmentCookieName(builder, "FirmaRandevu.TwoFactor.Dev")
                : "__Host-FirmaRandevu.TwoFactor";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = secureCookie;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.Path = "/";
            options.ExpireTimeSpan = TimeSpan.FromMinutes(5);
            options.SlidingExpiration = false;
            options.Events.OnSigningIn = async context =>
            {
                if (tenantMode) TenantIdentitySession.Stamp(context);
                var users = context.HttpContext.RequestServices.GetRequiredService<UserManager<AppUser>>();
                var userId = context.Principal?.FindFirstValue(ClaimTypes.Name);
                var user = userId is null ? null : await users.FindByIdAsync(userId);
                if (user?.SecurityStamp is not null && context.Principal?.Identity is ClaimsIdentity identity)
                {
                    identity.AddClaim(new Claim("mfa_security_stamp", user.SecurityStamp));
                }
                if (tenantMode)
                    await context.HttpContext.RequestServices.GetRequiredService<TenantSessions>().IssueAsync(context, challenge: true);
            };
            options.Events.OnValidatePrincipal = async context =>
            {
                if (tenantMode && !await context.HttpContext.RequestServices.GetRequiredService<TenantSessions>()
                    .ValidateAsync(context.HttpContext, context.Principal, challenge: true))
                {
                    context.RejectPrincipal();
                    return;
                }
                var users = context.HttpContext.RequestServices.GetRequiredService<UserManager<AppUser>>();
                var userId = context.Principal?.FindFirstValue(ClaimTypes.Name);
                var user = userId is null ? null : await users.FindByIdAsync(userId);
                var stamp = context.Principal?.FindFirstValue("mfa_security_stamp");
                if (user is null || !user.IsActive || !user.TwoFactorEnabled || string.IsNullOrEmpty(stamp) || stamp != user.SecurityStamp)
                {
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync(IdentityConstants.TwoFactorUserIdScheme);
                }
            };
        });
        builder.Services.Configure<SecurityStampValidatorOptions>(options =>
        {
            options.ValidationInterval = TimeSpan.Zero;
            options.OnRefreshingPrincipal = context =>
            {
                if (tenantMode && context.CurrentPrincipal is { } source && context.NewPrincipal is { } target)
                    TenantIdentitySession.CopyClaims(source, target);
                // Identity geçerli stamp sonrası kimliği yeniden kurar. Doğrulanmış
                // cookie'nin MFA bilgisini koru; Owner yetkisi yenilemede kaybolmasın.
                if (context.CurrentPrincipal?.HasClaim("amr", "mfa") == true &&
                    context.NewPrincipal?.Identity is ClaimsIdentity identity)
                {
                    identity.AddClaim(new Claim("amr", "mfa"));
                }
                return Task.CompletedTask;
            };
        });
        if (tenantMode)
        {
            var cookieManager = new TenantIdentitySession.TenantCookieManager();
            foreach (var scheme in new[] { IdentityConstants.ApplicationScheme, IdentityConstants.TwoFactorUserIdScheme,
                IdentityConstants.TwoFactorRememberMeScheme, IdentityConstants.ExternalScheme })
                builder.Services.AddOptions<CookieAuthenticationOptions>(scheme).Configure<TenantIdentityKeys, IHttpContextAccessor>(
                    (options, keys, context) =>
                    {
                        options.CookieManager = cookieManager;
                        options.TicketDataFormat = new TenantTicketFormat(keys, context, scheme);
                    });
        }
    }

    private static void ConfigureAccessProtection(WebApplicationBuilder builder, CookieSecurePolicy secureCookie, bool tenantMode)
    {
        builder.Services.AddAuthorizationBuilder()
            .AddPolicy("OwnMfaSetup", policy => policy.RequireRole("Owner", "Staff"))
            .AddPolicy("OwnMfaRecoveryCodes", policy => policy.RequireRole("Owner", "Staff").RequireClaim("amr", "mfa"))
            .AddPolicy("Owner", policy => policy.RequireRole("Owner").RequireClaim("amr", "mfa"))
            .AddPolicy(StaffReadAuthorization.Appointments, policy => policy.RequireStaffPermissions(StaffPermissions.AppointmentRead))
            .AddPolicy(StaffReadAuthorization.Personnel, policy => policy.RequireStaffPermissions(StaffPermissions.PersonnelRead))
            .AddPolicy(StaffReadAuthorization.Services, policy => policy.RequireStaffPermissions(StaffPermissions.ServiceRead))
            .AddPolicy(StaffReadAuthorization.CreateAppointment, policy => policy.RequireStaffPermissions(StaffReadAuthorization.AppointmentCreationGrants))
            .AddPolicy("PasswordChange", policy => policy.RequireAuthenticatedUser().RequireAssertion(context =>
                context.User.IsInRole("Owner")
                    ? context.User.HasClaim("amr", "mfa")
                    : context.User.IsInRole("Staff")));
        builder.Services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-CSRF-TOKEN";
            if (tenantMode) options.Cookie.Name = "FirmaRandevu.MT04B.Csrf";
            else if (builder.Environment.IsDevelopment() &&
                builder.Configuration["Auth:InstanceId"]?.StartsWith("firma-randevu-mt-", StringComparison.Ordinal) == true)
                options.Cookie.Name = DevelopmentCookieName(builder, "FirmaRandevu.Csrf.Dev");
            options.Cookie.SecurePolicy = secureCookie;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.HttpOnly = true;
        });
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (rejection, _) =>
            {
                var seconds = 0;
                if (rejection.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    seconds = (int)Math.Max(1, Math.Ceiling(retryAfter.TotalSeconds));
                    rejection.HttpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
                }
                var context = rejection.HttpContext;
                if (tenantMode && HttpMethods.IsGet(context.Request.Method) &&
                    context.GetEndpoint() is RouteEndpoint { RoutePattern.RawText: "/isletme/{slug}/giris" } &&
                    context.Request.RouteValues["slug"] is string slug && TenantSlug.IsValid(slug))
                {
                    await WriteTenantLoginRateLimitAsync(context, seconds);
                    return;
                }
                if (!TenantPublicBookingEndpoints.IsBookingApi(rejection.HttpContext) &&
                    !rejection.HttpContext.Request.Path.StartsWithSegments("/api/public-booking")) return;
                rejection.HttpContext.Response.Headers.CacheControl = "no-store";
                rejection.HttpContext.Response.Headers["Referrer-Policy"] = "no-referrer";
                await Results.Problem(statusCode: 429, title: "Çok fazla istek. Belirtilen bekleme süresinden sonra yeniden deneyin.")
                    .ExecuteAsync(rejection.HttpContext);
            };
            var global = PartitionedRateLimiter.Create<HttpContext, string>(_ =>
                RateLimitPartition.GetFixedWindowLimiter("all-requests", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 600,
                    Window = TimeSpan.FromMinutes(1)
                }));
            var bookingTenant = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                BookingTenantBucket(context) is { } bucket
                    ? RateLimitPartition.GetFixedWindowLimiter(bucket, _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 120,
                        Window = TimeSpan.FromMinutes(1)
                    })
                    : RateLimitPartition.GetNoLimiter(""));
            options.GlobalLimiter = tenantMode ? PartitionedRateLimiter.CreateChained(bookingTenant,
                PartitionedRateLimiter.Create<HttpContext, string>(context => RateLimitPartition.GetFixedWindowLimiter(
                    RequestNetworkBucket(context), _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 120,
                        Window = TimeSpan.FromMinutes(1)
                    })), global) : global;
            options.AddPolicy("login", context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    (context.Connection.RemoteIpAddress?.ToString() ?? "unknown") +
                    (tenantMode ? (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText : context.Request.Path.Value),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 10,
                        Window = TimeSpan.FromMinutes(5)
                    }));
            foreach (var policy in new[] { "staff-management", "service-management", "business-hours", "audit-log", "appointments", "booking-policy", "public-booking", "booking-verification", "booking-otp", "subscription" })
                options.AddPolicy(policy, context => RateLimitPartition.GetFixedWindowLimiter(
                RequestNetworkBucket(context), _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = policy is "booking-verification" or "booking-otp" ? 20 : policy is "appointments" or "public-booking" ? 60 : 30,
                    Window = TimeSpan.FromMinutes(1)
                }));
        });
    }

    private static string? BookingTenantBucket(HttpContext context) =>
        TenantPublicBookingEndpoints.IsBookingApi(context) && context.Request.RouteValues["slug"] is string slug && TenantSlug.IsValid(slug)
            ? slug : null;

    private static string RequestNetworkBucket(HttpContext context) =>
        BookingTenantBucket(context) is { } tenant
            ? $"{tenant}:{PublicBookingAbuse.Network(context.Connection.RemoteIpAddress).Network}"
            : context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private static Task WriteTenantLoginRateLimitAsync(HttpContext context, int seconds)
    {
        // Only repeat the tenant login document. Credential POSTs are never retried.
        var refresh = seconds is > 0 and <= 60 && !context.Request.QueryString.HasValue
            ? $"<meta http-equiv=\"refresh\" content=\"{seconds.ToString(CultureInfo.InvariantCulture)};url=?giris-tekrar=1\">"
            : "";
        return Results.Content($"""
            <!doctype html>
            <html lang="tr"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>Giriş için kısa bir ara</title>{refresh}</head><body><main>
            <h1>Giriş için kısa bir ara</h1><p>Çok fazla istek gönderildi. Biraz sonra aynı işletmede girişe devam edebilirsiniz.</p>
            <a href="?giris-tekrar=1">Giriş sayfasını tekrar aç</a>
            </main></body></html>
            """, "text/html; charset=utf-8", statusCode: StatusCodes.Status429TooManyRequests).ExecuteAsync(context);
    }
}
