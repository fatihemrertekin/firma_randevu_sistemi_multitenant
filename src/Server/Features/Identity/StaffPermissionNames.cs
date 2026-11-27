using Server.Infrastructure;

namespace Server.Features.Identity;

internal static class StaffPermissionNames
{
    private const StaffPermissions NeedsAppointmentRead =
        StaffPermissions.AppointmentCreate | StaffPermissions.AppointmentConfirm |
        StaffPermissions.AppointmentCancel | StaffPermissions.AppointmentReschedule |
        StaffPermissions.AppointmentReassign | StaffPermissions.AppointmentComplete |
        StaffPermissions.AppointmentNoShow | StaffPermissions.CustomerPhoneRead;

    private static readonly Dictionary<string, StaffPermissions> Named = Enum.GetValues<StaffPermissions>()
        .Where(value => value != StaffPermissions.None)
        .ToDictionary(value => value.ToString(), StringComparer.Ordinal);

    internal static string[] Format(StaffPermissions permissions) =>
        Named.Where(entry => (permissions & entry.Value) != 0).Select(entry => entry.Key).ToArray();

    internal static bool TryParse(string[]? names, out StaffPermissions permissions)
    {
        permissions = StaffPermissions.None;
        if (names is null || names.Length > Named.Count) return false;
        foreach (var name in names)
        {
            if (name is null || !Named.TryGetValue(name, out var value) || (permissions & value) != 0) return false;
            permissions |= value;
        }
        return (permissions & NeedsAppointmentRead) == 0 || permissions.HasFlag(StaffPermissions.AppointmentRead);
    }
}
