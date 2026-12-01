using Microsoft.EntityFrameworkCore;
using MimeKit;
using Server.Infrastructure;

namespace Server.Features.Identity;

public sealed class SmtpOwnerEmailDelivery(IdentityEmailOptions options, IServiceScopeFactory scopes,
    IIdentityEmailTransport transport, TimeProvider clock) : IOwnerEmailVerificationDelivery, IOwnerPasswordResetDelivery
{
    public bool Available => true;
    public bool CanDeliver(string email) => options.CanDeliver(email);

    public Task DeliverAsync(string email, string token, DateTimeOffset expiresAt, CancellationToken cancellationToken) =>
        SendAsync(email, token, expiresAt, "verify-owner-email", Guid.NewGuid(), cancellationToken);

    Task IOwnerPasswordResetDelivery.DeliverAsync(string email, string token, DateTimeOffset expiresAt,
        Guid deliveryId, CancellationToken cancellationToken) =>
        SendAsync(email, token, expiresAt, "reset-owner-password", deliveryId, cancellationToken);

    private async Task SendAsync(string email, string token, DateTimeOffset expiresAt, string purpose,
        Guid deliveryId, CancellationToken cancellationToken)
    {
        if (!CanDeliver(email) || expiresAt <= clock.GetUtcNow()) throw new IdentityEmailDeliveryException(false);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10), clock);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await ReserveAsync(db, options.DailyLimit, clock, timeout.Token);
        using var message = Compose(options.FromAddress, options.InstanceId, options.PublicOrigin, "/", email, token, expiresAt, purpose, deliveryId);
        await transport.SendAsync(message, cancellationToken, deadline.Token);
    }

    internal static async Task ReserveAsync(AppDbContext db, int dailyLimit, TimeProvider clock, CancellationToken token)
    {
        var day = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        // An atomic conditional upsert prevents concurrent sends from exceeding the installation's daily cap.
        var reserved = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "IdentityEmailQuotas" ("Day", "Attempts") VALUES ({day}, 1)
            ON CONFLICT ("Day") DO UPDATE SET "Attempts" = "IdentityEmailQuotas"."Attempts" + 1
            WHERE "IdentityEmailQuotas"."Attempts" < {dailyLimit}
            """, token);
        if (reserved != 1) throw new IdentityEmailDeliveryException(false);
    }

    internal static MimeMessage Compose(string fromAddress, string instanceId, Uri origin, string path, string email,
        string token, DateTimeOffset expiresAt, string purpose, Guid deliveryId)
    {
        var from = MailboxAddress.Parse(fromAddress);
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress("Randevu", from.Address));
        message.To.Add(MailboxAddress.Parse(email));
        message.MessageId = $"{deliveryId:N}.{OwnerRecoveryEmailEndpoints.Hash(instanceId)[..16]}@{from.Domain}";
        message.Subject = purpose == "verify-owner-email" ? "Hesap e-postanızı doğrulayın" : "Parolanızı yenileyin";
        var link = new Uri(origin, path + "#" + purpose + "=" + Uri.EscapeDataString(token));
        var description = purpose == "verify-owner-email" ? "Hesap e-postanızı doğrulamak için bağlantıyı açıp onaylayın:"
            : "Yeni parola belirlemek için bağlantıyı açın. Bu talebi siz yapmadıysanız iletiyi yok sayın:";
        var localExpiry = TimeZoneInfo.ConvertTime(expiresAt, TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul"));
        message.Body = new TextPart("plain")
        {
            Text = $"{description}\n{link.AbsoluteUri}\n\n" +
                $"Bağlantı 30 dakika geçerlidir. Son kullanım: {localExpiry:dd.MM.yyyy HH:mm} (Türkiye saati).\n" +
                "Bağlantıyı açmak parolanızı değiştirmez. İki aşamalı girişiniz korunur."
        };
        return message;
    }
}
