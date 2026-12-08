using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Server.Infrastructure;

namespace Server.Features.Identity;

internal static class ProductionOwnerHandoff
{
    private const string Provider = "FirmaRandevu.ProductionOwnerHandoff";
    private const string Permit = "Permit";

    internal static async Task<bool> ApplyAsync(IServiceProvider services, Guid tenantId, Guid operation, string email,
        string? action, string? grant, string? authenticator, string? code, string? password, CancellationToken token)
    {
        if (action == "prepare") return true;
        var db = services.GetRequiredService<AppDbContext>();
        var users = services.GetRequiredService<UserManager<AppUser>>();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        var owner = await db.Users.SingleOrDefaultAsync(row => row.Id == tenantId, token);
        if (owner is null && action == "issue" && !await db.Users.AnyAsync(token))
        {
            var roles = services.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
            if (!await roles.RoleExistsAsync("Owner") && !(await roles.CreateAsync(new IdentityRole<Guid>("Owner"))).Succeeded)
                return false;
            owner = new AppUser { Id = tenantId, UserName = email, Email = email, EmailConfirmed = false, IsActive = false };
            if (!(await users.CreateAsync(owner)).Succeeded || !(await users.AddToRoleAsync(owner, "Owner")).Succeeded) return false;
        }
        if (owner is null || owner.NormalizedEmail != users.NormalizeEmail(email) || await db.Users.CountAsync(token) != 1 ||
            !(await users.GetRolesAsync(owner)).SequenceEqual(["Owner"], StringComparer.Ordinal)) return false;

        var receipt = await users.GetAuthenticationTokenAsync(owner, Provider, Permit);
        var operationText = operation.ToString("N");
        if (action == "verify") return receipt == operationText + ":completed" && owner is
        { IsActive: true, EmailConfirmed: true, TwoFactorEnabled: true, PasswordHash: not null } &&
            await users.GetAuthenticatorKeyAsync(owner) is not null;
        if (grant is not { Length: 64 } || !grant.All(char.IsAsciiHexDigitUpper) || authenticator is not { Length: 32 } ||
            !authenticator.All(c => c is >= 'A' and <= 'Z' or >= '2' and <= '7')) return false;
        var proof = SHA256.HashData(Encoding.ASCII.GetBytes(grant + authenticator));
        var now = TimeProvider.System.GetUtcNow();
        if (action is "issue" or "renew")
        {
            if (owner.IsActive || owner.PasswordHash is not null || owner.TwoFactorEnabled) return false;
            if (receipt is not null)
            {
                if (receipt.Split(':') is not [var priorOperation, var expiryValue, var priorDigest] || priorOperation != operationText ||
                    !long.TryParse(expiryValue, NumberStyles.None, CultureInfo.InvariantCulture, out var priorExpiry)) return false;
                if (priorDigest == Convert.ToHexString(proof)) return true;
                if (action != "renew" || priorExpiry > now.ToUnixTimeSeconds()) return false;
            }
            var expiry = now.AddMinutes(20).ToUnixTimeSeconds();
            var value = $"{operationText}:{expiry.ToString(CultureInfo.InvariantCulture)}:{Convert.ToHexString(proof)}";
            if (!(await users.SetAuthenticationTokenAsync(owner, Provider, Permit, value)).Succeeded) return false;
        }
        else if (action == "complete")
        {
            if (receipt?.Split(':') is not [var expected, var deadline, var digest] || expected != operationText ||
                !long.TryParse(deadline, NumberStyles.None, CultureInfo.InvariantCulture, out var expires) || expires <= now.ToUnixTimeSeconds() ||
                digest.Length != 64 || !digest.All(char.IsAsciiHexDigitUpper) || !CryptographicOperations.FixedTimeEquals(proof, Convert.FromHexString(digest)) ||
                password is not { Length: >= 12 } || code is not { Length: 6 } || !code.All(char.IsAsciiDigit)) return false;
            if (!(await users.SetAuthenticationTokenAsync(owner, "[AspNetUserStore]", "AuthenticatorKey", authenticator)).Succeeded ||
                !await users.VerifyTwoFactorTokenAsync(owner, TokenOptions.DefaultAuthenticatorProvider, code) ||
                !(await users.AddPasswordAsync(owner, password)).Succeeded || !(await users.SetTwoFactorEnabledAsync(owner, true)).Succeeded)
                return false;
            // The management host admits this command only after independent recipient identity verification.
            owner.IsActive = true;
            owner.EmailConfirmed = true;
            if (!(await users.UpdateSecurityStampAsync(owner)).Succeeded ||
                !(await users.SetAuthenticationTokenAsync(owner, Provider, Permit, operationText + ":completed")).Succeeded) return false;
        }
        else return false;

        await transaction.CommitAsync(token);
        return true;
    }
}
