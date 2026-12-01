using System.Collections.Frozen;
using System.Security.Cryptography;
using System.Text;
using Server.Infrastructure;

namespace Server.Features.WhatsApp;

internal sealed record SyntheticWhatsAppProfile(string VerifyToken, string SigningKey, SyntheticWhatsAppAccount[] Accounts);

internal sealed record SyntheticWhatsAppAccount(Guid TenantId, string Slug, string WabaId, string PhoneId,
    Guid Generation, string Token, WhatsAppOptions.Review Review);

internal sealed class SyntheticWhatsAppAccounts
{
    private readonly FrozenDictionary<Guid, SyntheticWhatsAppAccount> tenants;
    private readonly FrozenDictionary<(string Waba, string Phone), SyntheticWhatsAppAccount> providers;
    internal string VerifyToken { get; }
    internal string SigningKey { get; }

    internal SyntheticWhatsAppAccounts(SyntheticWhatsAppProfile? profile)
    {
        var accounts = profile?.Accounts ?? [];
        if (profile is not null && (!HexSecret(profile.VerifyToken) || !HexSecret(profile.SigningKey) ||
            profile.VerifyToken == profile.SigningKey) || accounts.Length > 128 ||
            accounts.Any(account => account.TenantId == Guid.Empty || account.Generation == Guid.Empty ||
                !TenantSlug.IsValid(account.Slug) || !WhatsAppOptions.Identifier(account.WabaId) ||
                !WhatsAppOptions.Identifier(account.PhoneId) || !HexSecret(account.Token) ||
                account.Review is null || account.Review.InstanceId != account.TenantId.ToString("D") ||
                account.Review.WabaId != account.WabaId || account.Review.PhoneId != account.PhoneId) ||
            accounts.GroupBy(x => x.TenantId).Any(group => group.Count() > 1) ||
            accounts.GroupBy(x => x.Slug).Any(group => group.Count() > 1) ||
            accounts.GroupBy(x => x.WabaId).Any(group => group.Count() > 1) ||
            accounts.GroupBy(x => x.PhoneId).Any(group => group.Count() > 1) ||
            accounts.GroupBy(x => x.Token).Any(group => group.Count() > 1))
            throw new InvalidOperationException("MT05C sentetik WhatsApp eşleştirmesi geçersiz veya çakışıyor.");
        tenants = accounts.ToFrozenDictionary(account => account.TenantId);
        providers = accounts.ToFrozenDictionary(account => (account.WabaId, account.PhoneId));
        VerifyToken = profile?.VerifyToken ?? "";
        SigningKey = profile?.SigningKey ?? "";
    }

    private static bool HexSecret(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigitLower);

    internal SyntheticWhatsAppAccount? For(TenantRoute route) =>
        tenants.GetValueOrDefault(route.TenantId) is { } account && account.Slug == route.Slug ? account : null;

    internal SyntheticWhatsAppAccount? Find(string waba, string phone) => providers.GetValueOrDefault((waba, phone));
}

internal sealed class SyntheticWhatsAppApi(TenantRequest tenant, SyntheticWhatsAppAccounts accounts) : IWhatsAppCloudApi
{
    private SyntheticWhatsAppAccount? Account(string token)
    {
        var account = accounts.For(tenant.Route);
        return account is not null && token.Length == 64 &&
            CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(account.Token), Encoding.UTF8.GetBytes(token))
            ? account : null;
    }

    public Task<WhatsAppAccount?> ConnectAsync(string code, string wabaId, string phoneId, CancellationToken token) =>
        Task.FromResult<WhatsAppAccount?>(null);

    public Task<WhatsAppAccount?> InspectAsync(string accessToken, string wabaId, string phoneId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var account = Account(accessToken);
        return Task.FromResult(account?.WabaId == wabaId && account.PhoneId == phoneId
            ? new WhatsAppAccount(accessToken, "", true, true, phoneId) : null);
    }

    public Task<WhatsAppSendResult> SendAsync(string accessToken, string phoneId, WhatsAppMessage message, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(Account(accessToken)?.PhoneId == phoneId
            ? new WhatsAppSendResult("Accepted", $"local-{message.CorrelationId:N}")
            : new WhatsAppSendResult("InvalidToken"));
    }

    public Task<bool> DisconnectAsync(string accessToken, string wabaId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(Account(accessToken)?.WabaId == wabaId);
    }
}
