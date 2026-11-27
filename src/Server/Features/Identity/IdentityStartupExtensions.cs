using System.Security.Claims;
using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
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
        AddIdentityServices(builder);
        AddResetDeliveryServices(builder);
        ConfigureCookies(builder, secureCookie);
        ConfigureAccessProtection(builder, secureCookie);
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

    private static void AddIdentityServices(WebApplicationBuilder builder)
    {
        builder.Services.AddIdentity<AppUser, IdentityRole<Guid>>(options =>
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
        builder.Services.AddScoped<ISecurityStampValidator, ActiveSecurityStampValidator>();
    }

    private static void AddResetDeliveryServices(WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton(TimeProvider.System);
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
        builder.Services.AddSingleton<OwnerSelfServiceResetFlow>();
        builder.Services.AddHostedService<OwnerResetDeliveryWorker>();
        builder.Services.AddSingleton(PartitionedRateLimiter.Create<Guid, Guid>(ownerId =>
            RateLimitPartition.GetFixedWindowLimiter(ownerId, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(5)
            })));
    }

    private static string DevelopmentCookieName(WebApplicationBuilder builder, string name)
    {
        var instance = builder.Configuration["Auth:InstanceId"];
        return instance?.StartsWith("firma-randevu-mt-", StringComparison.Ordinal) == true ? $"{name}.{instance}" : name;
    }

    private static void ConfigureCookies(WebApplicationBuilder builder, CookieSecurePolicy secureCookie)
    {
        builder.Services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = builder.Environment.IsDevelopment()
                ? DevelopmentCookieName(builder, "FirmaRandevu.Dev")
                : "__Host-FirmaRandevu";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = secureCookie;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.Path = "/";
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = false;
            options.Events.OnSigningIn = context =>
            {
                if (context.HttpContext.Items[MfaEndpoints.PersistentRecoveryLogin] is true)
                    context.Properties.IsPersistent = true;
                if (context.Properties.IsPersistent && context.Properties.IssuedUtc is { } issuedUtc)
                    context.Properties.ExpiresUtc = issuedUtc.AddHours(12);
                return Task.CompletedTask;
            };
            options.Events.OnValidatePrincipal = async context =>
            {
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
            options.Cookie.Name = builder.Environment.IsDevelopment()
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
                var users = context.HttpContext.RequestServices.GetRequiredService<UserManager<AppUser>>();
                var userId = context.Principal?.FindFirstValue(ClaimTypes.Name);
                var user = userId is null ? null : await users.FindByIdAsync(userId);
                if (user?.SecurityStamp is not null && context.Principal?.Identity is ClaimsIdentity identity)
                {
                    identity.AddClaim(new Claim("mfa_security_stamp", user.SecurityStamp));
                }
            };
            options.Events.OnValidatePrincipal = async context =>
            {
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
    }

    private static void ConfigureAccessProtection(WebApplicationBuilder builder, CookieSecurePolicy secureCookie)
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
            if (builder.Environment.IsDevelopment() &&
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
                if (rejection.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    rejection.HttpContext.Response.Headers.RetryAfter = Math.Max(1, Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                if (!rejection.HttpContext.Request.Path.StartsWithSegments("/api/public-booking")) return;
                rejection.HttpContext.Response.Headers.CacheControl = "no-store";
                rejection.HttpContext.Response.Headers["Referrer-Policy"] = "no-referrer";
                await Results.Problem(statusCode: 429, title: "Çok fazla istek. Belirtilen bekleme süresinden sonra yeniden deneyin.")
                    .ExecuteAsync(rejection.HttpContext);
            };
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(_ =>
                RateLimitPartition.GetFixedWindowLimiter("all-requests", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 600,
                    Window = TimeSpan.FromMinutes(1)
                }));
            options.AddPolicy("login", context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    (context.Connection.RemoteIpAddress?.ToString() ?? "unknown") + context.Request.Path,
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 10,
                        Window = TimeSpan.FromMinutes(5)
                    }));
            foreach (var policy in new[] { "staff-management", "service-management", "business-hours", "audit-log", "appointments", "booking-policy", "public-booking", "booking-verification", "subscription" })
                options.AddPolicy(policy, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = policy == "booking-verification" ? 20 : policy is "appointments" or "public-booking" ? 60 : 30,
                    Window = TimeSpan.FromMinutes(1)
                }));
        });
    }
}
