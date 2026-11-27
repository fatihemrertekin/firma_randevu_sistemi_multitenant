using System.Net.Sockets;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace Server.Features.Identity;

public sealed class IdentityEmailDeliveryException(bool retryable, bool deliveryUncertain = false)
    : IOException("E-posta gönderimi tamamlanamadı.")
{
    public bool Retryable { get; } = retryable && !deliveryUncertain;
    public bool DeliveryUncertain { get; } = deliveryUncertain;
}

// The boundary is intentionally one operation; reset rules do not depend on MailKit.
public interface IIdentityEmailTransport
{
    Task SendAsync(MimeMessage message, CancellationToken cancellationToken, CancellationToken deadline = default);
}

public class SmtpIdentityEmailTransport(IdentityEmailOptions options,
    ILogger<SmtpIdentityEmailTransport> logger) : IIdentityEmailTransport
{
    protected virtual SmtpClient CreateClient() => new() { Timeout = 10000 };

    public async Task SendAsync(MimeMessage message, CancellationToken cancellationToken, CancellationToken deadline = default)
    {
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline);
        using var client = CreateClient();
        var submitting = false;
        // Default certificate validation remains enabled. STARTTLS must succeed; no plaintext fallback.
        try
        {
            await client.ConnectAsync(options.Host, options.Port,
                options.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls, operation.Token);
            await client.AuthenticateAsync(options.Username, options.Password, operation.Token);
            operation.Token.ThrowIfCancellationRequested();
            // A disconnect before the final SMTP response cannot prove the server rejected the message.
            submitting = true;
            await client.SendAsync(message, operation.Token);
        }
        catch (SmtpCommandException failure) when ((int)failure.StatusCode is >= 400 and < 600)
        {
            logger.LogWarning("SMTP sunucusu gönderimi reddetti. Durum kodu: {StatusCode}.", (int)failure.StatusCode);
            throw new IdentityEmailDeliveryException((int)failure.StatusCode < 500);
        }
        // TLS can wrap cancellation differently across platforms. The linked token identifies our cancellation.
        catch (Exception failure) when (failure is OperationCanceledException ||
            failure is SslHandshakeException && operation.IsCancellationRequested)
        {
            if (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                throw TimeoutFailure(submitting);
            if (submitting) throw new IdentityEmailDeliveryException(false, deliveryUncertain: true);
            throw new OperationCanceledException(operation.Token);
        }
        catch (Exception failure) when (IsTimeout(failure) ||
            (failure is IOException or SslHandshakeException) && IsTimeout(failure.InnerException))
        {
            throw TimeoutFailure(submitting);
        }
        catch (Exception failure) when (failure is AuthenticationException or SslHandshakeException or
            System.Security.Authentication.AuthenticationException or NotSupportedException)
        {
            logger.LogWarning("SMTP kimlik doğrulaması veya zorunlu TLS bağlantısı kurulamadı.");
            throw new IdentityEmailDeliveryException(false);
        }
        catch (Exception failure) when (failure is IOException or SocketException or SmtpProtocolException or SmtpCommandException)
        {
            logger.LogWarning(submitting
                ? "SMTP gönderiminin son yanıtı doğrulanamadı. Teslim durumu belirsiz."
                : "SMTP bağlantısı veya kimlik doğrulaması tamamlanamadı.");
            throw new IdentityEmailDeliveryException(!submitting, submitting);
        }
        // SMTP accepted the message. A failed QUIT must not cause an unnecessary resend.
        try { await client.DisconnectAsync(true, operation.Token); }
        catch (Exception failure) when (failure is IOException or SocketException or SmtpProtocolException or
            SmtpCommandException or OperationCanceledException or TimeoutException)
        {
        }
    }

    private static bool IsTimeout(Exception? failure) =>
        failure is TimeoutException or SocketException { SocketErrorCode: SocketError.TimedOut };

    private IdentityEmailDeliveryException TimeoutFailure(bool submitting)
    {
        logger.LogWarning(submitting
            ? "SMTP gönderimi zaman aşımına uğradı. Teslim durumu belirsiz."
            : "SMTP bağlantısı veya kimlik doğrulaması zaman aşımına uğradı.");
        return new IdentityEmailDeliveryException(!submitting, submitting);
    }
}
