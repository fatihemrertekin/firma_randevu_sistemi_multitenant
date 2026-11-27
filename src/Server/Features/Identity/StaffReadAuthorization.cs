using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Server.Infrastructure;

namespace Server.Features.Identity;

internal static class StaffReadAuthorization
{
    internal const string Appointments = "ReadAppointments";
    internal const string Personnel = "ReadPersonnel";
    internal const string Services = "ReadServices";
    internal const string CreateAppointment = "CreateAppointment";
    internal const StaffPermissions AppointmentCreationGrants = StaffPermissions.AppointmentRead | StaffPermissions.AppointmentCreate;

    internal static void RequireStaffPermissions(this AuthorizationPolicyBuilder policy, StaffPermissions permission, StaffPermissions anyOf = StaffPermissions.None) =>
        policy.RequireAuthenticatedUser().RequireClaim("amr", "mfa").RequireAssertion(async authorization =>
        {
            if (authorization.User.IsInRole("Owner")) return true;
            if (authorization.Resource is not HttpContext context || !authorization.User.IsInRole("Staff") ||
                !authorization.User.HasClaim("amr", "mfa") ||
                !Guid.TryParse(authorization.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
                return false;

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            var db = context.RequestServices.GetRequiredService<AppDbContext>();
            var grants = await db.StaffAccountPermissions.AsNoTracking()
                .Where(entry => entry.UserId == id && db.Users.Any(user => user.Id == id && user.IsActive && user.TwoFactorEnabled))
                .Select(entry => entry.Permissions).SingleOrDefaultAsync(timeout.Token);
            context.Items[typeof(StaffReadAuthorization)] = grants;
            return grants.HasFlag(permission) && (anyOf == StaffPermissions.None || (grants & anyOf) != StaffPermissions.None);
        });

    internal static bool CanReadCustomerPhone(HttpContext context) => context.User.IsInRole("Owner") ||
        GetGrants(context).HasFlag(StaffPermissions.CustomerPhoneRead);

    internal static StaffPermissions GetGrants(HttpContext context) =>
        context.Items.TryGetValue(typeof(StaffReadAuthorization), out var value) && value is StaffPermissions grants
            ? grants : StaffPermissions.None;

    // Account permission changes acquire the same user row lock before updating grants and the security stamp.
    internal static async Task<(AppUser? Actor, bool IsOwner, StaffPermissions Grants)> LockAppointmentActorAsync(
        HttpContext context, AppDbContext db, UserManager<AppUser> users, CancellationToken token)
    {
        var isOwner = context.User.IsInRole("Owner");
        var actor = await OwnerMutationAuthorization.LockAccountAsync(context, db, users, isOwner ? "Owner" : "Staff", token);
        var grants = actor is not null && !isOwner
            ? await db.StaffAccountPermissions.AsNoTracking().Where(row => row.UserId == actor.Id)
                .Select(row => row.Permissions).SingleOrDefaultAsync(token)
            : StaffPermissions.None;
        return (actor, isOwner, grants);
    }
}
