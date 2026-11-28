using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Server.Features.Identity;
using Server.Infrastructure;
using Server.Tests.Support;
using SubscriptionOperator;
using Xunit;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class TenantIdentityTests
{
    private const string AppCookie = "FirmaRandevu.MT04B.App.";
    private const string MfaCookie = "FirmaRandevu.MT04B.Mfa.";
    private const string CsrfCookie = "FirmaRandevu.MT04B.Csrf";
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static string Password() => "Aa!9" + Convert.ToHexString(RandomNumberGenerator.GetBytes(18));
    private readonly Guid userId = Guid.NewGuid();
    private readonly string stamp = Guid.NewGuid().ToString("N");
    private readonly string email = $"mt04b-{Guid.NewGuid():N}@example.test";

    [Fact]
    public void SyntheticIdentityCannotBeSelectedInProductionOrWithCommandLineArguments()
    {
        foreach (var environment in new[] { Environments.Production, Environments.Development })
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
            builder.Configuration.Sources.Clear();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["TenantRouting:Mode"] = "SyntheticIdentity" });
            var args = environment == Environments.Production ? Array.Empty<string>() : ["owner-setup"];
            Assert.Throws<InvalidOperationException>(() => TenantRoutingHost.SelectSynthetic(builder, args));
        }
    }

    [Fact(Explicit = true)]
    public async Task Browser()
    {
        await using var fixture = await StartAsync(browser: true);
        var (a, b) = (fixture.Targets[0], fixture.Targets[1]);
        var passwordA = Password();
        var passwordB = Password();
        await SeedAsync(fixture, a, passwordA, "Owner");
        await SeedAsync(fixture, b, passwordB, "Staff");
        var recoveryA = await SetMfaAsync(fixture, a);
        var recoveryB = await SetMfaAsync(fixture, b);
        var start = new ProcessStartInfo("node")
        {
            WorkingDirectory = OperatorTestEnvironment.RepoRoot(),
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.ArgumentList.Add("tests/Web.E2E/tenant-identity.cjs");
        using var process = Process.Start(start)!;
        try
        {
            await process.StandardInput.WriteAsync(JsonSerializer.Serialize(new
            {
                port = new Uri(fixture.App.Urls.Single()).Port, email,
                a = new { a.Slug, password = passwordA, recovery = recoveryA },
                b = new { b.Slug, password = passwordB, recovery = recoveryB }
            }));
            process.StandardInput.Close();
            var stdout = process.StandardOutput.ReadToEndAsync(Token);
            var stderr = process.StandardError.ReadToEndAsync(Token);
            await process.WaitForExitAsync(Token);
            Assert.True(process.ExitCode == 0, (await stdout) + (await stderr));
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
    }

    [Fact(Explicit = true)]
    public async Task CookiesAndCsrfAreBoundBeforeAnyWrongTenantAccountQuery()
    {
        await using var fixture = await StartAsync();
        var (a, b) = (fixture.Targets[0], fixture.Targets[1]);
        var passwordA = Password();
        var passwordB = Password();
        await SeedAsync(fixture, a, passwordA, "Owner");
        await SeedAsync(fixture, b, passwordB, "Staff");
        using var browser = fixture.Browser();
        var anonymousCsrf = await browser.CsrfAsync(a);
        Assert.Equal(HttpStatusCode.NoContent, await LoginAsync(browser, a, passwordA));
        using var account = await browser.GetAsync(a, "/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, account.StatusCode);
        await AssertForeignCookiesAsync(fixture, a, browser);

        using var audit = new IdentitySqlAudit(b.Credential.Database);
        var oldCookie = browser.Cookie(AppCookie + a.Id.ToString("N"));
        Assert.NotNull(oldCookie);
        using (var denied = await browser.GetAsync(b, "/api/auth/me"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
            Assert.False(denied.Headers.Contains("Set-Cookie"));
        }
        foreach (var invalidClaims in new[] { new[] { a.Id.ToString("D") }, Array.Empty<string>(),
                     ["bad-tenant"], [b.Id.ToString("D"), b.Id.ToString("D")] })
        {
            browser.SetCookie(AppCookie + b.Id.ToString("N"), MakeCookie(fixture, b, browser, invalidClaims));
            using var forged = await browser.GetAsync(b, "/api/auth/me");
            Assert.Equal(HttpStatusCode.Unauthorized, forged.StatusCode);
            Assert.False(forged.Headers.Contains("Set-Cookie"));
        }
        browser.SetCookie(AppCookie + b.Id.ToString("N"), oldCookie);
        using (var renamed = await browser.GetAsync(b, "/api/auth/me"))
            Assert.Equal(HttpStatusCode.Unauthorized, renamed.StatusCode);
        Assert.Equal(0, audit.Commands);
        browser.RemoveCookie(AppCookie + b.Id.ToString("N"));

        var oldCsrf = await browser.CsrfAsync(a);
        using var copiedCookies = fixture.Browser();
        copiedCookies.SetCookie(CsrfCookie, browser.Cookie(CsrfCookie)!);
        copiedCookies.SetCookie(TenantIdentitySession.SelectorCookie, browser.Cookie(TenantIdentitySession.SelectorCookie)!);
        using (var copied = await copiedCookies.SendAsync(b, "/api/auth/login", new { email, password = passwordB }, oldCsrf))
            Assert.Equal(HttpStatusCode.BadRequest, copied.StatusCode);
        using (var wrongCsrf = await browser.SendAsync(b, "/api/auth/login", new { email, password = passwordB }, oldCsrf))
            Assert.Equal(HttpStatusCode.BadRequest, wrongCsrf.StatusCode);
        using (var noCsrf = await browser.SendAsync(b, "/api/auth/login", new { email, password = passwordB }))
            Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
        using (var invalid = await browser.SendAsync(b, "/api/auth/login", new { email, password = passwordB }, oldCsrf + "!"))
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using (var wrongOrigin = await browser.SendAsync(b, "/api/auth/login", new { email, password = passwordB },
                   oldCsrf, origin: "http://outside.example.test"))
            Assert.Equal(HttpStatusCode.Forbidden, wrongOrigin.StatusCode);
        Assert.Equal(0, audit.Commands);
        using (var staleAnonymous = await browser.SendAsync(a, "/api/auth/logout", new { }, anonymousCsrf))
            Assert.Equal(HttpStatusCode.BadRequest, staleAnonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await LoginAsync(browser, b, passwordA));
        Assert.Equal(HttpStatusCode.NoContent, await LoginAsync(browser, b, passwordB));
        using var current = await browser.GetAsync(b, "/api/auth/me");
        Assert.True((await ReadAsync(current)).GetProperty("staffAccess").GetBoolean());
        using var oldLogout = await browser.PostWithCsrfAsync(a, "/api/auth/logout", new { });
        Assert.Equal(HttpStatusCode.Unauthorized, oldLogout.StatusCode);
        Assert.False(oldLogout.Headers.Contains("Set-Cookie"));
        using var bStillActive = await browser.GetAsync(b, "/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, bStillActive.StatusCode);
        using var aNotActive = await browser.GetAsync(a, "/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, aNotActive.StatusCode);

        using var aInSeparateBrowser = fixture.Browser();
        Assert.Equal(HttpStatusCode.NoContent, await LoginAsync(aInSeparateBrowser, a, passwordA));
        for (var index = 0; index < 3; index++)
        {
            var parallel = await Task.WhenAll(aInSeparateBrowser.GetAsync(a, "/api/auth/me"), browser.GetAsync(b, "/api/auth/me"));
            using var ownerResponse = parallel[0];
            using var staffResponse = parallel[1];
            Assert.False((await ReadAsync(ownerResponse)).GetProperty("staffAccess").GetBoolean());
            Assert.True((await ReadAsync(staffResponse)).GetProperty("staffAccess").GetBoolean());
        }

        using var bOwnerOnly = await browser.GetAsync(b, "/api/staff-accounts/");
        Assert.Equal(HttpStatusCode.Forbidden, bOwnerOnly.StatusCode);
        await InTenantAsync(fixture, b, async (users, _, _) =>
        {
            var user = await users.FindByIdAsync(userId.ToString());
            Assert.True((await users.UpdateSecurityStampAsync(user!)).Succeeded);
        });
        using var changedStamp = await browser.GetAsync(b, "/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, changedStamp.StatusCode);
    }

    [Fact(Explicit = true)]
    public async Task WrongTenantMfaChallengeDoesNotLookupUserOrConsumeRecoveryCode()
    {
        var clock = new MfaClock();
        await using var fixture = await StartAsync(mfaClock: clock);
        var (a, b) = (fixture.Targets[0], fixture.Targets[1]);
        var password = Password();
        await SeedAsync(fixture, a, password, "Owner");
        await SeedAsync(fixture, b, password, "Staff");
        var recovery = await SetMfaAsync(fixture, a);
        var recoveryB = await SetMfaAsync(fixture, b);
        using var browser = fixture.Browser();
        Assert.Equal(HttpStatusCode.Accepted, await LoginAsync(browser, a, password));
        using var status = await browser.GetAsync(a, "/api/auth/mfa/status");
        Assert.True((await ReadAsync(status)).GetProperty("pending").GetBoolean());
        using var audit = new IdentitySqlAudit(b.Credential.Database);
        var ticket = browser.Cookie(MfaCookie + a.Id.ToString("N"));
        Assert.NotNull(ticket);
        browser.SetCookie(MfaCookie + b.Id.ToString("N"), ticket);
        using (var denied = await browser.PostWithCsrfAsync(b, "/api/auth/mfa/recovery-login", new { code = recovery }))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
            Assert.False(denied.Headers.Contains("Set-Cookie"));
        }
        Assert.Equal(0, audit.Commands);
        using (var accepted = await browser.PostWithCsrfAsync(a, "/api/auth/mfa/recovery-login", new { code = recovery }))
            Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
        using var session = await browser.GetAsync(a, "/api/auth/me");
        var body = await ReadAsync(session);
        Assert.True(body.GetProperty("ownerAccess").GetBoolean());
        using var second = fixture.Browser();
        Assert.Equal(HttpStatusCode.Accepted, await LoginAsync(second, a, password));
        using var replay = await second.PostWithCsrfAsync(a, "/api/auth/mfa/recovery-login", new { code = recovery });
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, await LoginAsync(second, b, password));
        clock.Advance();
        using var expired = await second.PostWithCsrfAsync(b, "/api/auth/mfa/recovery-login", new { code = recoveryB });
        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
        await InTenantAsync(fixture, b, async (users, _, _) =>
        {
            var staff = (await users.FindByIdAsync(userId.ToString()))!;
            Assert.Equal(8, await users.CountRecoveryCodesAsync(staff));
        });
    }

    [Fact(Explicit = true)]
    public async Task MfaSetupAndLockoutStayInsideEachTenant()
    {
        await using var fixture = await StartAsync();
        var (a, b) = (fixture.Targets[0], fixture.Targets[1]);
        var password = Password();
        await SeedAsync(fixture, a, password, "Owner");
        await SeedAsync(fixture, b, password, "Staff");
        using var browser = fixture.Browser();
        using var unknown = await browser.PostWithCsrfAsync(b, "/api/auth/login", new { email = "unknown@example.test", password });
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        await InTenantAsync(fixture, b, async (users, _, _) =>
        {
            var staff = (await users.FindByIdAsync(userId.ToString()))!;
            staff.IsActive = false;
            Assert.True((await users.UpdateAsync(staff)).Succeeded);
        });
        Assert.Equal(HttpStatusCode.Unauthorized, await LoginAsync(browser, b, password));
        await InTenantAsync(fixture, b, async (users, _, _) =>
        {
            var staff = (await users.FindByIdAsync(userId.ToString()))!;
            staff.IsActive = true;
            Assert.True((await users.UpdateAsync(staff)).Succeeded);
        });
        var wrongPassword = Password();
        for (var attempt = 0; attempt < 5; attempt++)
            Assert.Equal(HttpStatusCode.Unauthorized, await LoginAsync(browser, b, wrongPassword));
        Assert.Equal(HttpStatusCode.Unauthorized, await LoginAsync(browser, b, password));
        Assert.Equal(HttpStatusCode.NoContent, await LoginAsync(browser, a, password));
        using var setup = await browser.PostWithCsrfAsync(a, "/api/auth/mfa/setup", new { password });
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        var key = (await ReadAsync(setup)).GetProperty("key").GetString()!;
        var code = AuthenticationTestSupport.GenerateAuthenticatorCode(key);
        using var enabled = await browser.PostWithCsrfAsync(a, "/api/auth/mfa/enable", new { password, code });
        Assert.Equal(HttpStatusCode.OK, enabled.StatusCode);
        using var revoked = await browser.GetAsync(a, "/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        using var challenge = await browser.PostWithCsrfAsync(a, "/api/auth/login", new { email, password, rememberMe = true });
        Assert.Equal(HttpStatusCode.Accepted, challenge.StatusCode);
        using var login = await browser.PostWithCsrfAsync(a, "/api/auth/mfa/login", new { code = AuthenticationTestSupport.GenerateAuthenticatorCode(key) });
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        Assert.Contains(login.Headers.GetValues("Set-Cookie"), value =>
            value.StartsWith(AppCookie, StringComparison.Ordinal) && value.Contains("expires=", StringComparison.OrdinalIgnoreCase));
        using var session = await browser.GetAsync(a, "/api/auth/me");
        Assert.True((await ReadAsync(session)).GetProperty("ownerAccess").GetBoolean());
        await InTenantAsync(fixture, b, async (users, _, _) =>
        {
            var staff = (await users.FindByIdAsync(userId.ToString()))!;
            Assert.True(await users.IsLockedOutAsync(staff));
            Assert.False(staff.TwoFactorEnabled);
            Assert.Equal(stamp, staff.SecurityStamp);
        });
    }

    [Fact(Explicit = true)]
    public async Task TokenProvidersAndEnvelopesUseSeparatePersistedTenantKeyRings()
    {
        await using var fixture = await StartAsync();
        Assert.DoesNotContain(fixture.App.Services.GetServices<IHostedService>(), worker =>
            worker is OwnerResetDeliveryWorker || worker.GetType().Name is "AppointmentPendingWorker" or "AppointmentReminderWorker");
        Assert.IsType<DisabledTenantDelivery>(fixture.App.Services.GetRequiredService<IOwnerPasswordResetDelivery>());
        Assert.Null(fixture.App.Services.GetService<IIdentityEmailTransport>());
        await using (var unbound = fixture.App.Services.CreateAsyncScope())
            Assert.Throws<TenantTargetException>(() => unbound.ServiceProvider.GetRequiredService<UserManager<AppUser>>());
        var (a, b) = (fixture.Targets[0], fixture.Targets[1]);
        var password = Password();
        await SeedAsync(fixture, a, password, "Owner");
        await SeedAsync(fixture, b, password, "Owner");
        string? token = null, envelope = null, invitationHash = null;
        var invitation = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        await InTenantAsync(fixture, a, async (users, identity, _) =>
        {
            var user = (await users.FindByIdAsync(userId.ToString()))!;
            token = await users.GeneratePasswordResetTokenAsync(user);
            envelope = identity.Protection.CreateProtector(IssueOwnerPasswordReset.EnvelopePurpose).Protect(token);
            invitationHash = identity.HashInvitation(invitation);
            Assert.True(await users.VerifyUserTokenAsync(user, "OwnerPasswordReset", "ResetPassword", token));
            Assert.False(await users.VerifyUserTokenAsync(user, "OwnerPasswordReset", "EmailConfirmation", token));
        });
        await InTenantAsync(fixture, b, async (users, identity, _) =>
        {
            var user = (await users.FindByIdAsync(userId.ToString()))!;
            Assert.Equal(stamp, user.SecurityStamp);
            Assert.False(await users.VerifyUserTokenAsync(user, "OwnerPasswordReset", "ResetPassword", token!));
            Assert.Throws<CryptographicException>(() => identity.Protection.CreateProtector(IssueOwnerPasswordReset.EnvelopePurpose).Unprotect(envelope!));
            Assert.NotEqual(invitationHash, identity.HashInvitation(invitation));
        });
        using var browser = fixture.Browser();
        using var observer = new IdentitySqlAudit(b.Credential.Database);
        using var reset = await browser.PostWithCsrfAsync(b, "/api/auth/reset-password",
            new { token = envelope, newPassword = password, confirmPassword = password });
        Assert.Equal(HttpStatusCode.BadRequest, reset.StatusCode);
        Assert.Equal(0, observer.Commands);
    }

    [Fact(Explicit = true)]
    public async Task OwnerResetOutboxAndGrantAreScopedAndConsumeOnce()
    {
        await using var fixture = await StartAsync(testDelivery: true);
        var (a, b) = (fixture.Targets[0], fixture.Targets[1]);
        var password = Password();
        await SeedAsync(fixture, a, password, "Owner");
        await SeedAsync(fixture, b, password, "Owner");
        var recovery = await SetMfaAsync(fixture, a);
        await SetMfaAsync(fixture, b);
        using var active = fixture.Browser();
        await CompleteMfaAsync(active, a, password, recovery);
        await InTenantAsync(fixture, a, async (users, _, services) =>
        {
            var db = services.GetRequiredService<AppDbContext>();
            db.OwnerRecoveryEmails.Add(new OwnerRecoveryEmail
            {
                OwnerId = userId, EmailHash = OwnerRecoveryEmailEndpoints.Hash(users.NormalizeEmail(email)!),
                StampHash = "synthetic-verified", RequestedAt = DateTimeOffset.UtcNow,
                ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(30), VerifiedAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync(Token);
        });
        using var anonymous = fixture.Browser();
        using var request = await anonymous.PostWithCsrfAsync(a, "/api/auth/password-reset-request", new { email });
        Assert.Equal(HttpStatusCode.Accepted, request.StatusCode);
        string? proof = null;
        await InTenantAsync(fixture, a, async (_, boundary, services) =>
        {
            var db = services.GetRequiredService<AppDbContext>();
            var job = await db.OwnerSelfServiceResets.SingleAsync(Token);
            proof = boundary.Protection.CreateProtector(OwnerSelfServiceResetFlow.OutboxPurpose).Unprotect(job.ProtectedPayload!);
            Assert.Equal(a.Id.ToString("D"), (await db.OwnerPasswordResetAudits.SingleAsync(Token)).InstanceId);
        });
        var newPassword = Password();
        var body = new { token = proof, newPassword, confirmPassword = newPassword };
        using (var observed = new IdentitySqlAudit(b.Credential.Database))
        {
            using var wrong = await anonymous.PostWithCsrfAsync(b, "/api/auth/reset-password", body);
            Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
            Assert.Equal(0, observed.Commands);
        }
        using var other = fixture.Browser();
        var resets = await Task.WhenAll(anonymous.PostWithCsrfAsync(a, "/api/auth/reset-password", body),
            other.PostWithCsrfAsync(a, "/api/auth/reset-password", body));
        using var first = resets[0];
        using var second = resets[1];
        Assert.Equal(new[] { HttpStatusCode.NoContent, HttpStatusCode.BadRequest }, resets.Select(item => item.StatusCode).Order());
        using var stale = await active.GetAsync(a, "/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, stale.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await LoginAsync(anonymous, a, password));
        Assert.Equal(HttpStatusCode.Accepted, await LoginAsync(anonymous, a, newPassword));
        Assert.Equal(HttpStatusCode.Accepted, await LoginAsync(other, b, password));
    }

    [Fact(Explicit = true)]
    public async Task StaffInvitationAndResetCannotWriteToAnotherTenant()
    {
        await using var fixture = await StartAsync();
        var (a, b) = (fixture.Targets[0], fixture.Targets[1]);
        var password = Password();
        await SeedAsync(fixture, a, password, "Owner");
        await SeedAsync(fixture, b, password, "Staff");
        var recovery = await SetMfaAsync(fixture, a);
        using var owner = fixture.Browser();
        using var staff = fixture.Browser();
        await CompleteMfaAsync(owner, a, password, recovery);
        var recipient = $"staff-{Guid.NewGuid():N}@example.test";
        using var issue = await owner.PostWithCsrfAsync(a, "/api/staff-invitations/",
            new { email = recipient, verifiedRecipient = true });
        Assert.Equal(HttpStatusCode.OK, issue.StatusCode);
        var inviteToken = (await ReadAsync(issue)).GetProperty("token").GetString();
        var staffPassword = Password();
        var invitation = new { email = recipient, token = inviteToken, password = staffPassword, confirmPassword = staffPassword };
        using (var observed = new IdentitySqlAudit(b.Credential.Database))
        {
            using var wrong = await staff.PostWithCsrfAsync(b, "/api/staff-invitations/accept", invitation);
            Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
            Assert.Equal(0, observed.Writes);
            using var denied = await owner.PostWithCsrfAsync(b, "/api/staff-accounts/" + userId + "/deactivate", new { version = stamp });
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
            Assert.Equal(0, observed.Writes);
        }
        using var accepted = await staff.PostWithCsrfAsync(a, "/api/staff-invitations/accept", invitation);
        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
        using var consumed = await staff.PostWithCsrfAsync(a, "/api/staff-invitations/accept", invitation);
        Assert.Equal(HttpStatusCode.BadRequest, consumed.StatusCode);
        var revokeRecipient = $"revoked-{Guid.NewGuid():N}@example.test";
        using var issueRevoke = await owner.PostWithCsrfAsync(a, "/api/staff-invitations/",
            new { email = revokeRecipient, verifiedRecipient = true });
        Assert.Equal(HttpStatusCode.OK, issueRevoke.StatusCode);
        var revokeDetails = await ReadAsync(issueRevoke);
        using var revoked = await owner.PostWithCsrfAsync(a, $"/api/staff-invitations/{revokeDetails.GetProperty("id").GetGuid()}/revoke", new { });
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        using var revokedAccept = await staff.PostWithCsrfAsync(a, "/api/staff-invitations/accept",
            new { email = revokeRecipient, token = revokeDetails.GetProperty("token").GetString(), password = staffPassword, confirmPassword = staffPassword });
        Assert.Equal(HttpStatusCode.BadRequest, revokedAccept.StatusCode);
        using var issueReset = await owner.PostWithCsrfAsync(a, "/api/staff-password-resets/",
            new { email = recipient, verifiedRecipient = true });
        Assert.Equal(HttpStatusCode.OK, issueReset.StatusCode);
        var token = (await ReadAsync(issueReset)).GetProperty("token").GetString();
        var newPassword = Password();
        var reset = new { token, newPassword, confirmPassword = newPassword };
        using (var observed = new IdentitySqlAudit(b.Credential.Database))
        {
            using var wrong = await staff.PostWithCsrfAsync(b, "/api/staff-password-resets/complete", reset);
            Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
            Assert.Equal(0, observed.Commands);
        }
        using var completed = await staff.PostWithCsrfAsync(a, "/api/staff-password-resets/complete", reset);
        Assert.Equal(HttpStatusCode.NoContent, completed.StatusCode);
        using var replay = await staff.PostWithCsrfAsync(a, "/api/staff-password-resets/complete", reset);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        await InTenantAsync(fixture, b, async (users, _, services) =>
        {
            Assert.Null(await users.FindByEmailAsync(recipient));
            Assert.True((await users.FindByIdAsync(userId.ToString()))!.IsActive);
            var db = services.GetRequiredService<AppDbContext>();
            Assert.False(await db.StaffInvitationAudits.AnyAsync(Token));
            Assert.False(await db.StaffPasswordResetAudits.AnyAsync(Token));
        });
    }

    private async Task CompleteMfaAsync(TestBrowser browser, Target target, string password, string recovery)
    {
        Assert.Equal(HttpStatusCode.Accepted, await LoginAsync(browser, target, password));
        using var accepted = await browser.PostWithCsrfAsync(target, "/api/auth/mfa/recovery-login", new { code = recovery });
        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
    }

    private async Task AssertForeignCookiesAsync(Fixture fixture, Target target, TestBrowser active)
    {
        var tenantCookieName = AppCookie + target.Id.ToString("N");
        var tenantCookie = active.Cookie(tenantCookieName);
        Assert.NotNull(tenantCookie);
        foreach (var surface in new[] { "legacy", "operator" })
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
            builder.Configuration.Sources.Clear();
            var keyPath = Path.Combine(fixture.RunDirectory, "keys", surface);
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:InstanceId"] = "firma-randevu-mt-fixture",
                ["Auth:KeysDirectory"] = keyPath,
                ["Operator:InstanceId"] = "firma-randevu-mt-fixture",
                ["Operator:KeysDirectory"] = keyPath
            });
            builder.Logging.ClearProviders();
            if (surface == "operator") builder.AddOperatorIdentity();
            else builder.AddApplicationIdentity();
            await using var services = builder.Services.BuildServiceProvider();
            var scheme = IdentityConstants.ApplicationScheme;
            var options = services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(scheme);
            Assert.Null(options.TicketDataFormat.Unprotect(tenantCookie));
            var selector = active.Cookie(TenantIdentitySession.SelectorCookie)!;
            var principal = new ClaimsPrincipal(new ClaimsIdentity([
                new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
                new Claim(TenantIdentitySession.TenantClaim, target.Id.ToString("D")),
                new Claim(TenantIdentitySession.SessionClaim, selector)
            ], scheme));
            var ticket = options.TicketDataFormat.Protect(new AuthenticationTicket(principal,
                new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddHours(1) }, scheme));
            using var foreign = fixture.Browser();
            foreign.SetCookie(TenantIdentitySession.SelectorCookie, selector);
            foreign.SetCookie(options.Cookie.Name!, ticket);
            using var observed = new IdentitySqlAudit(target.Credential.Database);
            using var denied = await foreign.GetAsync(target, "/api/auth/me");
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
            foreign.SetCookie(tenantCookieName, ticket);
            using var renamed = await foreign.GetAsync(target, "/api/auth/me");
            Assert.Equal(HttpStatusCode.Unauthorized, renamed.StatusCode);
            Assert.Equal(0, observed.Commands);
        }
    }

    private async Task SeedAsync(Fixture fixture, Target target, string password, string role)
    {
        await InTenantAsync(fixture, target, async (users, _, services) =>
        {
            var manager = services.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
            if (!await manager.RoleExistsAsync(role))
                Assert.True((await manager.CreateAsync(new IdentityRole<Guid>(role))).Succeeded);
            var user = new AppUser { Id = userId, UserName = email, Email = email, EmailConfirmed = true, IsActive = true, LockoutEnabled = true };
            Assert.True((await users.CreateAsync(user, password)).Succeeded);
            user.SecurityStamp = stamp;
            Assert.True((await users.UpdateAsync(user)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        });
    }

    private async Task<string> SetMfaAsync(Fixture fixture, Target target)
    {
        string? code = null;
        await InTenantAsync(fixture, target, async (users, _, _) =>
        {
            var user = (await users.FindByIdAsync(userId.ToString()))!;
            Assert.True((await users.ResetAuthenticatorKeyAsync(user)).Succeeded);
            Assert.True((await users.SetTwoFactorEnabledAsync(user, true)).Succeeded);
            code = (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 8))!.First();
            user.SecurityStamp = stamp;
            Assert.True((await users.UpdateAsync(user)).Succeeded);
        });
        return code!;
    }

    private static async Task InTenantAsync(Fixture fixture, Target target,
        Func<UserManager<AppUser>, IdentityBoundary, IServiceProvider, Task> operation)
    {
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        await provider.GetRequiredService<TenantRequest>().BindAsync(
            new TenantRoute(TenantSurface.Panel, target.Slug, target.Id, 1), fixture.Endpoint, target.Credential, Token);
        await operation(provider.GetRequiredService<UserManager<AppUser>>(), provider.GetRequiredService<IdentityBoundary>(), provider);
    }

    private async Task<HttpStatusCode> LoginAsync(TestBrowser browser, Target target, string password)
    {
        using var response = await browser.PostWithCsrfAsync(target, "/api/auth/login", new { email, password });
        return response.StatusCode;
    }

    private string MakeCookie(Fixture fixture, Target target, TestBrowser browser, IEnumerable<string> tenantClaims)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId.ToString()), new("AspNet.Identity.SecurityStamp", stamp),
            new(TenantIdentitySession.SessionClaim, browser.Cookie(TenantIdentitySession.SelectorCookie)!) };
        claims.AddRange(tenantClaims.Select(value => new Claim(TenantIdentitySession.TenantClaim, value)));
        var scheme = IdentityConstants.ApplicationScheme;
        var format = new TicketDataFormat(fixture.App.Services.GetRequiredService<TenantIdentityKeys>().ForTenant(target.Id)
            .CreateProtector("FirmaRandevu.TenantCookie.v1", scheme));
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, scheme)),
            new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddHours(1) }, scheme);
        return format.Protect(ticket);
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Token);

    private static async Task<Fixture> StartAsync(bool browser = false, bool testDelivery = false, MfaClock? mfaClock = null)
    {
        var root = OperatorTestEnvironment.RepoRoot();
        var manifestId = Environment.GetEnvironmentVariable("FIRMA_MT04B_FIXTURES");
        Assert.True(Guid.TryParseExact(manifestId, "N", out _), "MT04B fixture runner is required.");
        var dir = Path.Combine(root, ".local", "mt", "mt04a-p");
        var ids = JsonSerializer.Deserialize<string[]>(await ReadFileAsync(Path.Combine(dir, $"{manifestId}.identity.json")));
        Assert.NotNull(ids);
        Assert.Equal(2, ids.Length);
        Assert.NotEqual(ids[0], ids[1]);
        var targets = new Target[2];
        var accepted = TenantRoutingHost.LoadLocal(root);
        var credentials = new Dictionary<string, TenantCredential>();
        for (var index = 0; index < ids.Length; index++)
        {
            var id = ids[index];
            Assert.True(id.Length == 12 && id.All(char.IsAsciiHexDigitLower));
            var credential = JsonSerializer.Deserialize<TenantCredential>(await ReadFileAsync(Path.Combine(dir, $"{id}.credential.json")))!;
            Assert.Equal($"firma_randevu_mt_tenant_p{id}", credential.Database);
            Assert.Equal($"mt04_runtime_p{id}", credential.Role);
            Assert.Equal($"9f74af90-b599-4a93-ad29-{id}", credential.TenantId.ToString("D"));
            Assert.Equal("mt-local", credential.EndpointReference);
            credentials.Add($"mt04a-p-{id}", credential);
            targets[index] = new Target($"mtp-{id}", credential.TenantId, credential);
        }
        var settings = new TenantRoutingSettings
        {
            Platform = accepted.Platform, PlatformPassword = accepted.PlatformPassword,
            Endpoints = accepted.Endpoints, Credentials = credentials
        };
        var runDirectory = Path.Combine(root, ".local", "mt", "mt04b", "runs", manifestId!);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Development, ContentRootPath = Path.Combine(root, "src", "Server"),
            WebRootPath = browser ? Path.Combine(runDirectory, "web") : null
        });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["TenantRouting:Mode"] = "SyntheticIdentity" });
        builder.Logging.ClearProviders();
        if (!browser) builder.WebHost.UseTestServer();
        builder.AddTrustedReverseProxy();
        TenantRoutingHost.Add(builder, settings);
        builder.AddTenantApplicationIdentity(settings, Path.Combine(runDirectory, "keys"));
        if (testDelivery) builder.Services.AddSingleton<IOwnerPasswordResetDelivery, SyntheticDelivery>();
        if (mfaClock is not null)
            builder.Services.Configure<CookieAuthenticationOptions>(IdentityConstants.TwoFactorUserIdScheme, options => options.TimeProvider = mfaClock);
        var app = builder.Build();
        TenantRoutingHost.Map(app, tenantIdentity: true);
        try { await app.StartAsync(Token); }
        catch { await app.DisposeAsync(); throw; }
        return new Fixture(app, targets, accepted.Endpoints["mt-local"], runDirectory);
    }

    private sealed class SyntheticDelivery : IOwnerPasswordResetDelivery
    {
        public bool CanDeliver(string email) => email.EndsWith("@example.test", StringComparison.Ordinal);
        public Task DeliverAsync(string email, string token, DateTimeOffset expiresAt, Guid deliveryId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No delivery worker may run in this fixture.");
    }

    private sealed class MfaClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance() => now = now.AddMinutes(6);
    }

    private static async Task<string> ReadFileAsync(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("MT04B fixture path redirected.");
        return await File.ReadAllTextAsync(path, Token);
    }

    private sealed record Target(string Slug, Guid Id, TenantCredential Credential)
    {
        public string Prefix => $"/isletme/{Slug}";
    }

    private sealed record Fixture(WebApplication App, Target[] Targets, TenantEndpoint Endpoint, string RunDirectory) : IAsyncDisposable
    {
        public TestBrowser Browser() => new(App.GetTestClient());
        public ValueTask DisposeAsync() => App.DisposeAsync();
    }

    private sealed class TestBrowser(HttpClient client) : IDisposable
    {
        private readonly Dictionary<string, string> cookies = new(StringComparer.Ordinal);
        public string? Cookie(string name) => cookies.GetValueOrDefault(name);
        public void SetCookie(string name, string value) => cookies[name] = value;
        public void RemoveCookie(string name) => cookies.Remove(name);
        public async Task<string> CsrfAsync(Target target)
        {
            using var response = await GetAsync(target, "/api/auth/csrf");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await ReadAsync(response)).GetProperty("token").GetString()!;
        }
        public Task<HttpResponseMessage> GetAsync(Target target, string path) => SendAsync(target, path);
        public async Task<HttpResponseMessage> PostWithCsrfAsync(Target target, string path, object body) =>
            await SendAsync(target, path, body, await CsrfAsync(target));

        public async Task<HttpResponseMessage> SendAsync(Target target, string path, object? body = null, string? csrf = null,
            string host = TenantRoutePath.PanelHost, string? origin = null)
        {
            using var message = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, target.Prefix + path);
            message.Headers.Host = host;
            if (cookies.Count != 0) message.Headers.Add("Cookie", string.Join("; ", cookies.Select(pair => $"{pair.Key}={pair.Value}")));
            if (csrf is not null) message.Headers.Add("X-CSRF-TOKEN", csrf);
            if (origin is not null) message.Headers.Add("Origin", origin);
            if (body is not null) message.Content = JsonContent.Create(body);
            var response = await client.SendAsync(message, Token);
            if (response.Headers.TryGetValues("Set-Cookie", out var incoming))
                foreach (var header in incoming)
                {
                    var pair = header.Split(';', 2)[0].Split('=', 2);
                    if (pair[1].Length == 0) cookies.Remove(pair[0]);
                    else cookies[pair[0]] = pair[1];
                }
            return response;
        }
        public void Dispose() => client.Dispose();
    }

    private sealed class IdentitySqlAudit : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        private readonly string database;
        private readonly IDisposable listeners;
        private readonly List<IDisposable> subscriptions = [];
        private int commands;
        private int writes;
        public int Commands => Volatile.Read(ref commands);
        public int Writes => Volatile.Read(ref writes);
        public IdentitySqlAudit(string database)
        {
            this.database = database;
            listeners = DiagnosticListener.AllListeners.Subscribe(this);
        }
        public void OnNext(DiagnosticListener listener)
        {
            if (listener.Name == "Microsoft.EntityFrameworkCore") subscriptions.Add(listener.Subscribe(this,
                name => name == RelationalEventId.CommandExecuting.Name));
        }
        public void OnNext(KeyValuePair<string, object?> item)
        {
            if (item.Value is CommandEventData data && data.Command.Connection?.Database == database &&
                (data.Command.CommandText.Contains("\"AspNet", StringComparison.Ordinal) ||
                 data.Command.CommandText.Contains("\"Staff", StringComparison.Ordinal) ||
                 data.Command.CommandText.Contains("PasswordResetAudit", StringComparison.Ordinal)))
            {
                Interlocked.Increment(ref commands);
                if (new[] { "INSERT", "UPDATE", "DELETE" }.Any(verb => data.Command.CommandText.TrimStart().StartsWith(verb, StringComparison.Ordinal)))
                    Interlocked.Increment(ref writes);
            }
        }
        public void OnError(Exception error) { }
        public void OnCompleted() { }
        public void Dispose()
        {
            listeners.Dispose();
            foreach (var subscription in subscriptions) subscription.Dispose();
        }
    }
}
