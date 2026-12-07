using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using MimeKit;
using Server.Infrastructure;

namespace Server.Features.Identity;

internal sealed class SyntheticOwnerEmailDelivery(AppDbContext db, TenantRequest tenant, IServer server,
    IIdentityEmailTransport transport, TimeProvider clock, TenantDeployment? staging = null) : IOwnerEmailVerificationDelivery, IOwnerPasswordResetDelivery
{
    public bool Available => true;

    public bool CanDeliver(string email) => IdentityEmailOptions.IsAddress(email) &&
        email.EndsWith(".test", StringComparison.OrdinalIgnoreCase);

    public Task DeliverAsync(string email, string token, DateTimeOffset expiresAt, CancellationToken cancellationToken) =>
        SendAsync(email, token, expiresAt, "verify-owner-email", "/eposta-dogrula", Guid.NewGuid(), cancellationToken);

    Task IOwnerPasswordResetDelivery.DeliverAsync(string email, string token, DateTimeOffset expiresAt, Guid deliveryId,
        CancellationToken cancellationToken) =>
        SendAsync(email, token, expiresAt, "reset-owner-password", "/parola-yenile", deliveryId, cancellationToken);

    private async Task SendAsync(string email, string token, DateTimeOffset expiresAt, string purpose, string page, Guid deliveryId,
        CancellationToken cancellationToken)
    {
        var route = tenant.Route;
        if (!CanDeliver(email) || expiresAt <= clock.GetUtcNow())
            throw new IdentityEmailDeliveryException(false);
        var origin = staging is null ? LocalOrigin() : new UriBuilder(Uri.UriSchemeHttps, staging.PanelHost).Uri;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10), clock);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        await tenant.ConfirmCurrentAsync(timeout.Token);
        if (purpose == "reset-owner-password") await ConfirmResetAsync(deliveryId, email, timeout.Token);
        await SmtpOwnerEmailDelivery.ReserveAsync(db, 50, clock, timeout.Token);
        if (purpose == "reset-owner-password") await ConfirmResetAsync(deliveryId, email, timeout.Token);
        await tenant.ConfirmCurrentAsync(timeout.Token);
        using var message = SmtpOwnerEmailDelivery.Compose("no-reply@firma.test", route.TenantId.ToString("D"), origin,
            $"/isletme/{route.Slug}{page}", email, token, expiresAt, purpose, deliveryId);
        await transport.SendAsync(message, cancellationToken, deadline.Token);
    }

    private Uri LocalOrigin()
    {
        var binding = server.Features.Get<IServerAddressesFeature>()?.Addresses.SingleOrDefault();
        if (!Uri.TryCreate(binding, UriKind.Absolute, out var listen) || listen.Scheme != "http" || listen.Host != "127.0.0.1")
            throw new IdentityEmailDeliveryException(false);
        return new UriBuilder(Uri.UriSchemeHttp, TenantRoutePath.PanelHost, listen.Port).Uri;
    }

    private async Task ConfirmResetAsync(Guid grant, string recipient, CancellationToken token)
    {
        var now = clock.GetUtcNow();
        var candidate = await (from reset in db.OwnerSelfServiceResets.AsNoTracking()
                               join user in db.Users on reset.OwnerId equals user.Id
                               join recovery in db.OwnerRecoveryEmails on user.Id equals recovery.OwnerId
                               where reset.GrantId == grant && reset.Status == "Processing" && reset.LeaseUntil > now &&
                                   reset.ExpiresAt > now && user.IsActive && user.Email == recipient
                               select new { Reset = reset, User = user, Recovery = recovery }).SingleOrDefaultAsync(token);
        if (candidate is null || !OwnerSelfServiceResetFlow.Matches(candidate.Reset, candidate.User, candidate.Recovery))
            throw new IdentityEmailDeliveryException(false);
    }
}

internal sealed class SyntheticIdentityEmailTransport : IIdentityEmailTransport
{
    private readonly Queue<(string Recipient, string MessageId, string Body)> deliveries = new();

    internal bool TryTake(out (string Recipient, string MessageId, string Body) message)
    {
        lock (deliveries) return deliveries.TryDequeue(out message);
    }

    public Task SendAsync(MimeMessage message, CancellationToken cancellationToken, CancellationToken deadline = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        deadline.ThrowIfCancellationRequested();
        var to = message.To.Mailboxes.Single().Address;
        if (!to.EndsWith(".test", StringComparison.OrdinalIgnoreCase) ||
            message.MessageId is not { } id || message.TextBody is not { } body)
            throw new IdentityEmailDeliveryException(false);
        lock (deliveries)
        {
            if (deliveries.Count >= 32) _ = deliveries.Dequeue();
            deliveries.Enqueue((to, id, body));
        }
        return Task.CompletedTask;
    }
}
