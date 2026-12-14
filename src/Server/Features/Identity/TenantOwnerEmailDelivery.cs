using Npgsql;
using Server.Infrastructure;

namespace Server.Features.Identity;

internal sealed class TenantOwnerEmailDelivery(AppDbContext db, TenantRequest tenant, IdentityBoundary identity,
    TenantOwnerEmailOptions options, TenantResolver resolver, IIdentityEmailTransport transport, TimeProvider clock)
    : IOwnerEmailVerificationDelivery, IOwnerPasswordResetDelivery
{
    public bool Available => options.IsEnabled(tenant.Route.TenantId);
    public bool CanDeliver(string email) => Available && options.Smtp.CanDeliver(email);

    public async Task DeliverAsync(string email, string token, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        var deliveryId = Guid.NewGuid();
        var hash = OwnerRecoveryEmailEndpoints.TokenHash(token, identity);
        try
        {
            await SendAsync(email, token, expiresAt, deliveryId, hash, cancellationToken);
        }
        catch (IdentityEmailDeliveryException failure) when (failure.Retryable && !cancellationToken.IsCancellationRequested)
        {
            // Verification is request-bound. Repeat only a definite temporary failure, with new quota reservations.
            await SendAsync(email, token, expiresAt, deliveryId, hash, cancellationToken);
        }
    }

    Task IOwnerPasswordResetDelivery.DeliverAsync(string email, string token, DateTimeOffset expiresAt,
        Guid deliveryId, CancellationToken cancellationToken) =>
        SendAsync(email, token, expiresAt, deliveryId, verificationHash: null, cancellationToken);

    private async Task SendAsync(string email, string token, DateTimeOffset expiresAt, Guid deliveryId,
        string? verificationHash, CancellationToken cancellationToken)
    {
        if (!CanDeliver(email) || expiresAt <= clock.GetUtcNow()) throw new IdentityEmailDeliveryException(false);
        var verification = verificationHash is not null;
        var purpose = verification ? "verify-owner-email" : "reset-owner-password";
        var page = verification ? "/eposta-dogrula" : "/parola-yenile";
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(verification ? 5 : 10), clock);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            await ConfirmAsync();
            // A tenant that has used its own allowance must not consume the shared allowance.
            await SmtpOwnerEmailDelivery.ReserveAsync(db, options.Smtp.DailyLimit, clock, budget.Token);
            if (!await resolver.ReserveOwnerSmtpAttemptAsync(budget.Token))
                throw new IdentityEmailDeliveryException(false);
            await ConfirmAsync();
        }
        catch (NpgsqlException failure)
        {
            throw new IdentityEmailDeliveryException(failure.IsTransient);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new IdentityEmailDeliveryException(true);
        }

        var route = tenant.Route;
        using var message = SmtpOwnerEmailDelivery.Compose(options.Smtp.FromAddress, route.TenantId.ToString("D"),
            options.Smtp.PublicOrigin, $"/isletme/{route.Slug}{page}", email, token, expiresAt, purpose, deliveryId);
        await transport.SendAsync(message, cancellationToken, deadline.Token);

        async Task ConfirmAsync()
        {
            await tenant.ConfirmCurrentAsync(budget.Token);
            var now = clock.GetUtcNow();
            if (verificationHash is { } hash)
                await TenantOwnerEmailProof.ConfirmVerificationAsync(db, email, hash, expiresAt, now, budget.Token);
            else
                await TenantOwnerEmailProof.ConfirmResetAsync(db, deliveryId, email, now, budget.Token);
        }
    }
}
