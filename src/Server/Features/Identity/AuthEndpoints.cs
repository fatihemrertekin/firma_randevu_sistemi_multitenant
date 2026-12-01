using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Server.Infrastructure;

namespace Server.Features.Identity;

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder app) => MapAuthEndpoints(app, tenantMode: false);

    internal static void MapAuthEndpoints(this IEndpointRouteBuilder app, bool tenantMode)
    {
        var auth = app.MapGroup("/api/auth");
        OwnerSelfServiceResetFlow.MapEndpoint(auth);

        auth.MapGet("/csrf", (HttpContext context, IAntiforgery antiforgery) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (tenantMode) context.RequestServices.GetRequiredService<TenantSessions>().EnsureFamily(context);
            return Results.Ok(new { token = antiforgery.GetAndStoreTokens(context).RequestToken });
        }).AllowAnonymous().WithMetadata(TenantManagementEndpoints.Probe);
        if (tenantMode)
            auth.MapGet("/mfa/status", async (HttpContext context, IAuthenticationService authentication) =>
                Results.Ok(new { pending = (await authentication.AuthenticateAsync(context, IdentityConstants.TwoFactorUserIdScheme)).Succeeded }))
                .AllowAnonymous();

        auth.MapPost("/login", async (
            LoginRequest request,
            HttpContext context,
            IAntiforgery antiforgery,
            UserManager<AppUser> users,
            SignInManager<AppUser> signIn) =>
        {
            if (!await HasValidCsrfAsync(antiforgery, context))
            {
                return AuthEndpoints.InvalidCsrf();
            }

            if (string.IsNullOrWhiteSpace(request.Email) || request.Email.Length > 254 ||
                string.IsNullOrEmpty(request.Password) || request.Password.Length > 1024)
            {
                return Results.Problem(statusCode: StatusCodes.Status400BadRequest,
                    title: "E-posta ve parola gerekli.");
            }

            var sessions = tenantMode ? context.RequestServices.GetRequiredService<TenantSessions>() : null;
            await using var transition = sessions is null ? null : await sessions.BeginAsync(context);
            if (tenantMode && transition is null) return InvalidCsrf();
            var user = await users.FindByEmailAsync(request.Email.Trim());
            if (user is null)
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized,
                    title: "E-posta veya parola hatalı.");
            }

            if (tenantMode) context.Items[TenantIdentitySession.Starting] = request.RememberMe;
            var result = await signIn.PasswordSignInAsync(user, request.Password,
                isPersistent: request.RememberMe, lockoutOnFailure: true);
            if (result.RequiresTwoFactor)
            {
                return Results.Json(new { requiresTwoFactor = true }, statusCode: StatusCodes.Status202Accepted);
            }
            if (!result.Succeeded)
            {
                if (transition is not null) await transition.CommitAsync(context.RequestAborted);
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized,
                    title: "E-posta veya parola hatalı.");
            }

            return Results.NoContent();
        }).AllowAnonymous().RequireRateLimiting("login").WithMetadata(TenantSessions.TransitionEndpoint);

        auth.MapPost("/logout", async (
            HttpContext context,
            IAntiforgery antiforgery,
            SignInManager<AppUser> signIn) =>
        {
            if (!await HasValidCsrfAsync(antiforgery, context))
            {
                return AuthEndpoints.InvalidCsrf();
            }

            if (tenantMode && !await context.RequestServices.GetRequiredService<TenantSessions>().RevokeAsync(context))
                return Results.Unauthorized();

            await signIn.SignOutAsync();
            return Results.NoContent();
        }).AllowAnonymous().WithMetadata(TenantSessions.TransitionEndpoint);

        auth.MapGet("/me", async (
            HttpContext context,
            UserManager<AppUser> users,
            AppDbContext db,
            IAuthorizationService authorization) =>
        {
            var user = await users.GetUserAsync(context.User);
            var ownerAccess = await authorization.AuthorizeAsync(context.User, "Owner");
            return user is null
                ? Results.Unauthorized()
                : Results.Ok(new
                {
                    email = user.Email,
                    mfaEnabled = user.TwoFactorEnabled,
                    ownerAccess = ownerAccess.Succeeded,
                    staffAccess = context.User.IsInRole("Staff"),
                    staffPermissions = context.User.IsInRole("Staff") && !context.User.IsInRole("Owner") &&
                        user.TwoFactorEnabled && context.User.HasClaim("amr", "mfa")
                        ? StaffPermissionNames.Format(await db.StaffAccountPermissions.AsNoTracking()
                            .Where(entry => entry.UserId == user.Id).Select(entry => entry.Permissions)
                            .SingleOrDefaultAsync(context.RequestAborted)) : Array.Empty<string>()
                });
        }).RequireAuthorization(policy => policy.RequireRole("Owner", "Staff"));

        auth.MapMfaEndpoints();
        auth.MapMfaRecoveryCodeEndpoints();
        auth.MapPasswordEndpoints();
        auth.MapPasswordResetEndpoints();
        auth.MapOwnerRecoveryEmailEndpoints();
        app.MapStaffInvitationEndpoints();
        app.MapStaffPasswordResetEndpoints();
        app.MapStaffAccountEndpoints();
    }

    internal static IResult InvalidCsrf() => Results.Problem(statusCode: 400,
        title: "Geçersiz istek doğrulaması.",
        extensions: new Dictionary<string, object?> { ["code"] = "csrf_invalid" });

    internal static async Task<bool> HasValidCsrfAsync(IAntiforgery antiforgery, HttpContext context)
    {
        try
        {
            await antiforgery.ValidateRequestAsync(context);
            return true;
        }
        catch (AntiforgeryValidationException)
        {
            return false;
        }
    }

    public sealed record LoginRequest(string Email, string Password, bool RememberMe = false);
}
