namespace Server.Infrastructure;

[Flags]
public enum StaffPermissions
{
    None = 0,
    AppointmentRead = 1 << 0,
    AppointmentCreate = 1 << 1,
    AppointmentConfirm = 1 << 2,
    AppointmentCancel = 1 << 3,
    AppointmentReschedule = 1 << 4,
    AppointmentReassign = 1 << 5,
    AppointmentComplete = 1 << 6,
    AppointmentNoShow = 1 << 7,
    PersonnelRead = 1 << 8,
    ServiceRead = 1 << 9,
    CustomerPhoneRead = 1 << 10
}

public sealed class StaffAccountPermission
{
    public Guid UserId { get; set; }
    public StaffPermissions Permissions { get; set; }
}

public sealed class StaffPermissionAudit
{
    public Guid Id { get; set; }
    public Guid StaffId { get; set; }
    public Guid ActorId { get; set; }
    public StaffPermissions Previous { get; set; }
    public StaffPermissions Current { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
}
