using System.Buffers.Binary;
using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Server.Infrastructure;

namespace Server.Features.Identity;

internal sealed class TenantSessions(AppDbContext db, TenantRequest tenant, TenantIdentityKeys keys, TimeProvider clock)
{
    internal const string FamilyClaim = "fr:family";
    internal const string IdClaim = "fr:session-id";
    internal const string VersionClaim = "fr:session-version";
    private const string CookiePrefix = "FirmaRandevu.MT06C.Family";
    private sealed class TransitionEndpointMetadata;
    internal static readonly object TransitionEndpoint = new TransitionEndpointMetadata();
    private DbSet<TenantSession> Sessions => db.Set<TenantSession>();
    private Guid TenantId => tenant.Route.TenantId;
    private string FamilyCookie => $"{CookiePrefix}.{TenantId:N}";
    private IDataProtector FamilyProtection => keys.ForTenant(TenantId).CreateProtector("FirmaRandevu.TenantSessionFamily.v1");
    private IDbContextTransaction? transition;
    private Guid? responseFamily;

    internal void EnsureFamily(HttpContext context)
    {
        if (Family(context) is not null) return;
        responseFamily = Guid.NewGuid();
        context.Response.Cookies.Append(FamilyCookie, FamilyProtection.Protect(responseFamily.Value.ToString("D")), new CookieOptions
        {
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            MaxAge = TimeSpan.FromDays(30)
        });
    }

    internal Guid? AntiforgeryFamily(HttpContext context) => Family(context) ?? responseFamily;

    private Guid? Family(HttpContext context)
    {
        if (!context.Request.Cookies.TryGetValue(FamilyCookie, out var value) || value.Length > 256) return null;
        try
        {
            return Guid.TryParseExact(FamilyProtection.Unprotect(value), "D", out var id) && id != Guid.Empty ? id : null;
        }
        catch (Exception error) when (error is CryptographicException or FormatException) { return null; }
    }

    private readonly record struct Proof(Guid Family, Guid Id, Guid User, long Version, string Hash, bool Challenge);

    private Proof? Read(HttpContext context, ClaimsPrincipal? principal, bool challenge)
    {
        if (!TenantIdentitySession.Matches(context, principal) || Family(context) is not { } family ||
            !Guid.TryParseExact(principal?.FindFirstValue(FamilyClaim), "D", out var claimFamily) || family != claimFamily ||
            !Guid.TryParseExact(principal?.FindFirstValue(IdClaim), "D", out var id) || id == Guid.Empty ||
            !Guid.TryParse(principal?.FindFirstValue(challenge ? ClaimTypes.Name : ClaimTypes.NameIdentifier), out var user) ||
            !long.TryParse(principal?.FindFirstValue(VersionClaim), NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version <= 0 ||
            TenantIdentitySession.Incoming(context) is not { } selector)
            return null;
        return new(family, id, user, version, OwnerRecoveryEmailEndpoints.Hash(selector), challenge);
    }

    private IQueryable<TenantSession> Current(Proof proof)
    {
        var id = TenantId;
        var now = clock.GetUtcNow();
        return Sessions.Where(x => x.TenantId == id && x.FamilyId == proof.Family && x.IsChallenge == proof.Challenge &&
            x.SessionId == proof.Id && x.UserId == proof.User && x.Version == proof.Version && x.ProofHash == proof.Hash &&
            x.RevokedAt == null && x.ExpiresAt > now);
    }

    internal async Task<bool> ValidateAsync(HttpContext context, ClaimsPrincipal? principal, bool challenge)
    {
        using var timing = tenant.Performance.Measure("session.validate");
        if (Read(context, principal, challenge) is not { } proof) return false;
        if (!challenge && IsProtectedWrite(context))
        {
            // Acquisition and validation use separate statements, so the latter sees any preceding logout commit.
            tenant.PinIdentityConnection();
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_lock_shared(70809, {LockKey(proof.Family)})", context.RequestAborted);
        }
        return await Current(proof).AnyAsync(context.RequestAborted);
    }

    private static bool IsProtectedWrite(HttpContext context) =>
        !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method) && !HttpMethods.IsOptions(context.Request.Method) &&
        context.GetEndpoint()?.Metadata.GetMetadata<TransitionEndpointMetadata>() is null;

    // The first key reserves a namespace separate from admission (70808,1) and the ledger lock.
    private static int LockKey(Guid family) => BinaryPrimitives.ReadInt32BigEndian(family.ToByteArray());

    internal async Task<IDbContextTransaction?> BeginAsync(HttpContext context, bool completingChallenge = false)
    {
        if (Family(context) is not { } family) return null;
        Proof? proof = null;
        string? challengeStamp = null;
        if (completingChallenge)
        {
            var authentication = await context.AuthenticateAsync(IdentityConstants.TwoFactorUserIdScheme);
            if (!authentication.Succeeded || (proof = Read(context, authentication.Principal, challenge: true)) is null) return null;
            challengeStamp = authentication.Principal?.FindFirstValue("mfa_security_stamp");
        }
        var transaction = await LockAsync(family, context.RequestAborted);
        try
        {
            if (proof is { } pending)
            {
                db.ChangeTracker.Clear();
                var account = await db.Users.FromSqlInterpolated($"SELECT * FROM \"AspNetUsers\" WHERE \"Id\" = {pending.User} FOR UPDATE")
                    .SingleOrDefaultAsync(context.RequestAborted);
                if (account is not { IsActive: true, TwoFactorEnabled: true } || account.SecurityStamp != challengeStamp ||
                    !await Current(pending).AnyAsync(context.RequestAborted))
                {
                    await transaction.DisposeAsync();
                    return null;
                }
            }
            transition = transaction;
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    private async Task<IDbContextTransaction> LockAsync(Guid family, CancellationToken token)
    {
        tenant.PinIdentityConnection();
        var transaction = await db.Database.BeginTransactionAsync(token);
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(70809, {LockKey(family)})", token);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    internal async Task IssueAsync(CookieSigningInContext context, bool challenge)
    {
        var http = context.HttpContext;
        var principal = context.Principal ?? throw new TenantTargetException();
        if (transition is not { } transaction)
        {
            // RefreshSignIn after a successful account change keeps the already validated family and session.
            if (challenge || Read(http, http.User, challenge: false) is null) throw new TenantTargetException();
            TenantIdentitySession.CopyClaims(http.User, principal);
            return;
        }
        if (Family(http) is not { } family || !Guid.TryParse(principal.FindFirstValue(challenge ? ClaimTypes.Name : ClaimTypes.NameIdentifier), out var user) ||
            principal.FindFirstValue(TenantIdentitySession.SessionClaim) is not { } selector || context.Properties.ExpiresUtc is not { } expires)
            throw new TenantTargetException();

        var token = http.RequestAborted;
        var now = clock.GetUtcNow();
        await PurgeExpiredAsync(db, now, token);
        var row = await Sessions.FindAsync([TenantId, family, challenge], token);
        if (row is null)
        {
            row = new() { TenantId = TenantId, FamilyId = family, IsChallenge = challenge };
            Sessions.Add(row);
        }
        row.UserId = user;
        row.SessionId = Guid.NewGuid();
        row.ProofHash = OwnerRecoveryEmailEndpoints.Hash(selector);
        row.Version = checked(row.Version + 1);
        row.IssuedAt = now;
        row.ExpiresAt = expires;
        row.RevokedAt = null;
        if (!challenge)
        {
            // Recovery-code consumption and session activation use the same EF transaction.
            await Sessions.Where(x => x.TenantId == TenantId && x.FamilyId == family && x.IsChallenge && x.RevokedAt == null)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.RevokedAt, now), token);
        }
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        transition = null;
        TenantIdentitySession.Replace(principal, FamilyClaim, family.ToString("D"));
        TenantIdentitySession.Replace(principal, IdClaim, row.SessionId.ToString("D"));
        TenantIdentitySession.Replace(principal, VersionClaim, row.Version.ToString(CultureInfo.InvariantCulture));
    }

    internal async Task<bool> RevokeAsync(HttpContext context)
    {
        var proof = Read(context, context.User, challenge: false);
        if (proof is null)
        {
            var challenge = await context.AuthenticateAsync(IdentityConstants.TwoFactorUserIdScheme);
            if (challenge.Succeeded) proof = Read(context, challenge.Principal, challenge: true);
        }
        if (proof is not { } current) return false;
        var token = context.RequestAborted;
        await using var transaction = await LockAsync(current.Family, token);
        if (!await Current(current).AnyAsync(token)) return false;
        var now = clock.GetUtcNow();
        await Sessions.Where(x => x.TenantId == TenantId && x.FamilyId == current.Family && x.RevokedAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.RevokedAt, now), token);
        await transaction.CommitAsync(token);
        return true;
    }

    internal static Task<int> PurgeExpiredAsync(AppDbContext db, DateTimeOffset now, CancellationToken token) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            DELETE FROM "TenantSessions" WHERE "SessionId" IN (
                SELECT "SessionId" FROM "TenantSessions" WHERE "ExpiresAt" <= {now}
                ORDER BY "ExpiresAt" LIMIT 64 FOR UPDATE SKIP LOCKED
            )
            """, token);
}
