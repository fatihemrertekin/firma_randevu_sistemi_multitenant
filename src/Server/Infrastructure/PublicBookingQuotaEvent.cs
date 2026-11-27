namespace Server.Infrastructure;

public sealed class PublicBookingQuotaEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string PhoneHash { get; set; } = "";
    public string IpHash { get; set; } = "";
    public DateTimeOffset OccurredAt { get; set; }
}
