using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace SubscriptionOperator;

public sealed class OperatorUser : IdentityUser<Guid> { }

public sealed class OperatorIdentityDb(DbContextOptions<OperatorIdentityDb> options)
    : IdentityDbContext<OperatorUser, IdentityRole<Guid>, Guid>(options);

internal static class OperatorIdentity
{
    internal static void AddOperatorIdentity(this WebApplicationBuilder builder, OperatorStaging? staging = null)
    {
        builder.Services.AddDbContext<OperatorIdentityDb>((services, o) =>
        {
            var connection = new Npgsql.NpgsqlConnectionStringBuilder(Required(services.GetRequiredService<IConfiguration>(), "ConnectionStrings:OperatorIdentity"))
            { Timeout = 5, CommandTimeout = 15, MaxPoolSize = 8, IncludeErrorDetail = false };
            o.UseNpgsql(connection.ConnectionString);
        });
        var protection = builder.Services.AddDataProtection();
        if (staging is not null)
            protection.ProtectKeysWithCertificate(staging.Certificate).UnprotectKeysWithAnyCertificate(staging.Certificate);
        builder.Services.AddOptions<DataProtectionOptions>().Configure<IConfiguration>((o, c) =>
            o.ApplicationDiscriminator = "subscription-operator:" + Required(c, "Operator:InstanceId"));
        builder.Services.AddOptions<KeyManagementOptions>().Configure<IConfiguration, ILoggerFactory>((o, c, log) =>
            o.XmlRepository = new FileSystemXmlRepository(new DirectoryInfo(Required(c, "Operator:KeysDirectory")), log));
        builder.Services.AddIdentity<OperatorUser, IdentityRole<Guid>>(options =>
        {
            options.User.RequireUniqueEmail = true;
            options.SignIn.RequireConfirmedEmail = true;
            options.Password.RequiredLength = 12;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        }).AddEntityFrameworkStores<OperatorIdentityDb>().AddDefaultTokenProviders();
        builder.Services.AddScoped<OperatorSessions>();
        var secure = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        var instance = builder.Configuration["Operator:InstanceId"];
        var cookieSuffix = instance?.StartsWith("firma-randevu-mt-", StringComparison.Ordinal) == true ? "." + instance : "";
        builder.Services.ConfigureApplicationCookie(o =>
        {
            o.Cookie.Name = builder.Environment.IsDevelopment() ? "SubscriptionOperator.Dev" + cookieSuffix : "__Host-SubscriptionOperator";
            o.Cookie.Path = "/";
            o.Cookie.HttpOnly = true; o.Cookie.SecurePolicy = secure; o.Cookie.SameSite = SameSiteMode.Strict;
            o.ExpireTimeSpan = TimeSpan.FromHours(8); o.SlidingExpiration = false;
            o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
            o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
            o.Events.OnSigningIn = OperatorSessions.IssueApplicationAsync;
            o.Events.OnValidatePrincipal = async c =>
            {
                var users = c.HttpContext.RequestServices.GetRequiredService<UserManager<OperatorUser>>();
                var sessions = c.HttpContext.RequestServices.GetRequiredService<OperatorSessions>();
                var principal = c.Principal;
                if (principal is null) { c.RejectPrincipal(); return; }
                var user = await users.GetUserAsync(principal);
                if (user is null || !await sessions.ValidAsync(principal, user, false, c.HttpContext.RequestAborted)) c.RejectPrincipal();
                c.ShouldRenew = false;
            };
        });
        builder.Services.Configure<CookieAuthenticationOptions>(IdentityConstants.TwoFactorUserIdScheme, o =>
        {
            o.Cookie.Name = builder.Environment.IsDevelopment() ? "SubscriptionOperator.Mfa.Dev" + cookieSuffix : "__Host-SubscriptionOperator.Mfa";
            o.Cookie.Path = "/";
            o.Cookie.HttpOnly = true; o.Cookie.SecurePolicy = secure; o.Cookie.SameSite = SameSiteMode.Strict;
            o.ExpireTimeSpan = TimeSpan.FromMinutes(5); o.SlidingExpiration = false;
            o.Events.OnSigningIn = OperatorSessions.IssueChallengeAsync;
        });
        builder.Services.AddAntiforgery(o =>
        {
            o.HeaderName = "X-CSRF-TOKEN";
            o.Cookie.Name = builder.Environment.IsDevelopment() ? "SubscriptionOperator.Csrf.Dev" + cookieSuffix : "__Host-SubscriptionOperator.Csrf";
            o.Cookie.Path = "/";
            o.Cookie.HttpOnly = true; o.Cookie.SecurePolicy = secure; o.Cookie.SameSite = SameSiteMode.Strict;
        });
        builder.Services.AddAuthorization(o =>
        {
            o.AddPolicy("OperatorSetup", p => p.RequireAuthenticatedUser().RequireRole("Operator"));
            o.AddPolicy("Operator", p => p.RequireAuthenticatedUser().RequireRole("Operator").RequireClaim("amr", "mfa"));
        });
    }

    private static string Required(IConfiguration config, string name) => string.IsNullOrWhiteSpace(config[name])
        ? throw new InvalidOperationException("Operatör kimlik veritabanı, kurulum kimliği ve ayrı anahtar dizini gerekli.")
        : config[name] ?? throw new InvalidOperationException("Operatör yapılandırması eksik.");

    internal static Task<bool> VerifyProductionRoleAsync(OperatorIdentityDb identity, string? address, CancellationToken token) =>
        identity.Database.SqlQuery<bool>($"""
            SELECT EXISTS (
                SELECT 1 FROM pg_roles r JOIN pg_database d ON d.datname = current_database()
                WHERE r.rolname = 'operator_identity_user' AND current_user = r.rolname AND session_user = r.rolname
                  AND d.datname = 'firma_randevu_mt_operator' AND host(inet_server_addr()) = {address}
                  AND inet_server_port() = 5432 AND r.oid <> d.datdba
                  AND r.rolcanlogin AND NOT (r.rolsuper OR r.rolcreatedb OR r.rolcreaterole OR r.rolreplication OR r.rolbypassrls OR r.rolinherit)
                  AND NOT EXISTS (SELECT FROM pg_auth_members m WHERE m.member = r.oid)
                  AND NOT has_database_privilege(r.oid, d.oid, 'CREATE,TEMP')
                  AND NOT EXISTS (SELECT FROM pg_namespace s WHERE has_schema_privilege(r.oid, s.oid, 'CREATE'))
                  AND NOT EXISTS (SELECT FROM pg_database other WHERE other.datallowconn AND other.oid <> d.oid
                      AND has_database_privilege(r.oid, other.oid, 'CONNECT'))
            ) AS "Value"
            """).SingleAsync(token);

    internal static async Task<bool> Csrf(HttpContext context, IAntiforgery antiforgery)
    {
        try { await antiforgery.ValidateRequestAsync(context); return true; }
        catch (AntiforgeryValidationException) { return false; }
    }
    internal static IResult InvalidCsrf() => Results.Problem(statusCode: 400, title: "İstek doğrulanamadı. Yeniden deneyin.",
        extensions: new Dictionary<string, object?> { ["code"] = "csrf_invalid" });

    internal static void MapOperatorIdentity(this WebApplication app)
    {
        var auth = app.MapGroup("/api/auth").RequireRateLimiting("auth");
        auth.MapGet("/csrf", (HttpContext c, IAntiforgery a) => Results.Ok(new { token = a.GetAndStoreTokens(c).RequestToken }));
        auth.MapPost("/login", LoginAsync);
        auth.MapGet("/me", async (HttpContext c, UserManager<OperatorUser> users) =>
        {
            var user = await users.GetUserAsync(c.User);
            return user is null ? Results.Unauthorized() : Results.Ok(new { user.Email, mfaEnabled = user.TwoFactorEnabled, operatorAccess = user.TwoFactorEnabled && c.User.HasClaim("amr", "mfa") });
        }).RequireAuthorization("OperatorSetup");
        auth.MapPost("/logout", LogoutAsync);
        auth.MapPost("/mfa/login", MfaLoginAsync);
        auth.MapPost("/mfa/setup", (Setup request, HttpContext c, IAntiforgery a, OperatorSessions sessions, UserManager<OperatorUser> users, SignInManager<OperatorUser> signIn) =>
            SetupAsync(request, c, a, sessions, users, signIn, false)).RequireAuthorization("OperatorSetup");
        auth.MapPost("/mfa/enable", (Setup request, HttpContext c, IAntiforgery a, OperatorSessions sessions, UserManager<OperatorUser> users, SignInManager<OperatorUser> signIn) =>
            SetupAsync(request, c, a, sessions, users, signIn, true)).RequireAuthorization("OperatorSetup");
    }

    private static async Task<IResult> LoginAsync(Login request, HttpContext c, IAntiforgery a, UserManager<OperatorUser> users,
        SignInManager<OperatorUser> signIn, OperatorSessions sessions)
    {
        if (!await Csrf(c, a)) return InvalidCsrf();
        if (string.IsNullOrWhiteSpace(request.Email) || request.Email.Length > 254 || string.IsNullOrEmpty(request.Password) || request.Password.Length > 1024)
            return Results.Problem(statusCode: 400, title: "E-posta ve parola gerekli.");
        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is null) return Results.Unauthorized();
        var epoch = user.SecurityStamp;
        return await sessions.WithUserAsync<IResult>(user.Id, Results.Unauthorized(), async (current, token) =>
        {
            if (current.SecurityStamp != epoch || !await users.IsInRoleAsync(current, "Operator")) return Results.Unauthorized();
            if (await users.IsLockedOutAsync(current)) return Results.Unauthorized();
            var result = await signIn.PasswordSignInAsync(current, request.Password, false, true);
            if (result.IsLockedOut) await sessions.InvalidateAsync(current, token);
            return result.RequiresTwoFactor ? Results.Json(new { requiresTwoFactor = true }, statusCode: 202)
                : result.Succeeded ? Results.NoContent() : Results.Unauthorized();
        }, c.RequestAborted);
    }

    private static async Task<IResult> LogoutAsync(HttpContext c, IAntiforgery a, SignInManager<OperatorUser> signIn, OperatorSessions sessions)
    {
        if (!await Csrf(c, a)) return InvalidCsrf();
        var applicationId = OperatorSessions.UserId(c.User);
        var pending = (await c.AuthenticateAsync(IdentityConstants.TwoFactorUserIdScheme)).Principal;
        if ((applicationId ?? OperatorSessions.UserId(pending, true)) is { } id)
            await sessions.WithUserAsync(id, false, async (user, token) =>
            {
                var principal = applicationId.HasValue ? c.User : pending!;
                if (await sessions.ValidAsync(principal, user, !applicationId.HasValue, token))
                    await sessions.InvalidateAsync(user, token);
                return true;
            }, c.RequestAborted);
        await signIn.SignOutAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> MfaLoginAsync(Code request, HttpContext c, IAntiforgery a, SignInManager<OperatorUser> signIn, OperatorSessions sessions)
    {
        if (!await Csrf(c, a)) return InvalidCsrf();
        if (string.IsNullOrWhiteSpace(request.Value) || request.Value.Length > 32) return Results.BadRequest();
        var pending = (await c.AuthenticateAsync(IdentityConstants.TwoFactorUserIdScheme)).Principal;
        if (pending is null || OperatorSessions.UserId(pending, true) is not { } id) return Results.Unauthorized();
        return await sessions.WithUserAsync<IResult>(id, Results.Unauthorized(), async (user, token) =>
        {
            if (!await sessions.ValidAsync(pending, user, true, token)) return Results.Unauthorized();
            var result = request.Recovery
                ? await signIn.TwoFactorRecoveryCodeSignInAsync(request.Value.Trim())
                : await signIn.TwoFactorAuthenticatorSignInAsync(request.Value.Replace(" ", "", StringComparison.Ordinal), false, false);
            if (result.Succeeded) await sessions.ConsumeChallengeAsync(user, pending, token);
            if (result.IsLockedOut) await sessions.InvalidateAsync(user, token);
            return result.Succeeded ? Results.NoContent() : Results.Unauthorized();
        }, c.RequestAborted);
    }

    private static async Task<IResult> SetupAsync(Setup request, HttpContext c, IAntiforgery a, OperatorSessions sessions,
        UserManager<OperatorUser> users, SignInManager<OperatorUser> signIn, bool enable)
    {
        if (!await Csrf(c, a)) return InvalidCsrf();
        if (OperatorSessions.UserId(c.User) is not { } userId) return Results.Unauthorized();
        return await sessions.WithUserAsync<IResult>(userId, Results.Unauthorized(), async (user, token) =>
        {
            if (!await sessions.ValidAsync(c.User, user, false, token)) return Results.Unauthorized();
            if (user.TwoFactorEnabled) return Results.Conflict();
            if (string.IsNullOrEmpty(request.Password) || request.Password.Length > 1024 || !await users.CheckPasswordAsync(user, request.Password))
            {
                await users.AccessFailedAsync(user);
                if (await users.IsLockedOutAsync(user)) await sessions.InvalidateAsync(user, token);
                return Results.Unauthorized();
            }
            if (!enable)
            {
                if (!(await users.ResetAuthenticatorKeyAsync(user)).Succeeded) throw new InvalidOperationException("MFA anahtarı oluşturulamadı.");
                await users.ResetAccessFailedCountAsync(user);
                await signIn.RefreshSignInAsync(user);
                return Results.Ok(new { key = await users.GetAuthenticatorKeyAsync(user) });
            }
            if (request.Value is not { Length: 6 } || !request.Value.All(char.IsAsciiDigit) ||
                !await users.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, request.Value))
            {
                await users.AccessFailedAsync(user);
                if (await users.IsLockedOutAsync(user)) await sessions.InvalidateAsync(user, token);
                return Results.BadRequest();
            }
            if (!(await users.SetTwoFactorEnabledAsync(user, true)).Succeeded || !(await users.ResetAccessFailedCountAsync(user)).Succeeded)
                throw new InvalidOperationException("MFA açılamadı.");
            await sessions.InvalidateAsync(user, token);
            var codes = (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 8))?.ToArray();
            if (codes is not { Length: 8 }) throw new InvalidOperationException("Kurtarma kodları oluşturulamadı.");
            await signIn.SignOutAsync();
            return Results.Ok(new { recoveryCodes = codes });
        }, c.RequestAborted);
    }

    internal sealed record Login(string Email, string Password);
    internal sealed record Code(string Value, bool Recovery = false);
    internal sealed record Setup(string Password, string? Value = null);
}
