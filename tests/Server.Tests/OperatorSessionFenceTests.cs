using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Server.Tests.Support;
using SubscriptionOperator;
using Xunit;
using static Server.Tests.Support.OperatorTestEnvironment;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class OperatorSessionFenceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task LogoutAcrossRestartRejectsOtherSessionsAndPendingMfa()
    {
        await using var env = new OperatorTestEnvironment();
        await env.StartAsync();
        using var first = await env.LoginAsync();
        using var pending = env.App.CreateClient();
        using var started = await Post(pending, "/api/auth/login", new { Email, Password });
        Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);

        using var services = env.App.Services.CreateScope();
        var users = services.ServiceProvider.GetRequiredService<UserManager<OperatorUser>>();
        var user = await users.FindByEmailAsync(Email) ?? throw new InvalidOperationException();
        var key = await users.GetAuthenticatorKeyAsync(user) ?? throw new InvalidOperationException();
        using var restarted = env.Factory();
        using var delayed = env.App.CreateClient();
        using (var login = await Post(delayed, "/api/auth/login", new { Email, Password })) Assert.Equal(HttpStatusCode.Accepted, login.StatusCode);
        using var completedMfa = await Post(delayed, "/api/auth/mfa/login", new { value = AuthenticationTestSupport.GenerateAuthenticatorCode(key) });
        Assert.Equal(HttpStatusCode.NoContent, completedMfa.StatusCode);
        var delayedTicket = Assert.Single(completedMfa.Headers.GetValues("Set-Cookie"), value =>
            value.StartsWith("SubscriptionOperator.Dev=", StringComparison.Ordinal)).Split(';', 2)[0];
        using var afterRestart = restarted.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        using (var session = await env.LoginAsync(restarted))
        using (var active = await session.GetAsync("/api/auth/me", Token)) Assert.Equal(HttpStatusCode.OK, active.StatusCode);
        using (var logout = await Post(first, "/api/auth/logout", new { })) Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        using var late = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        late.Headers.Add("Cookie", delayedTicket);
        using var delayedDenied = await afterRestart.SendAsync(late, Token);
        Assert.Equal(HttpStatusCode.Unauthorized, delayedDenied.StatusCode);
        foreach (var client in new[] { first, delayed })
        {
            using var denied = await client.GetAsync("/api/auth/me", Token);
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        }
        using var deniedMfa = await Post(pending, "/api/auth/mfa/login", new { value = AuthenticationTestSupport.GenerateAuthenticatorCode(key) });
        Assert.Equal(HttpStatusCode.Unauthorized, deniedMfa.StatusCode);
    }

    [Fact]
    public async Task LockoutDoesNotResurrectOldSessionsWhenUnlocked()
    {
        await using var env = new OperatorTestEnvironment();
        await env.StartAsync();
        using var old = await env.LoginAsync();
        using var incorrect = env.App.CreateClient();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var denied = await Post(incorrect, "/api/auth/login", new { Email, Password = "Synthetic!WrongPassword" });
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        }
        using var scope = env.App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<OperatorUser>>();
        var user = await users.FindByEmailAsync(Email) ?? throw new InvalidOperationException();
        Assert.True(await users.IsLockedOutAsync(user));
        var stamp = user.SecurityStamp;
        using (var denied = await Post(incorrect, "/api/auth/login", new { Email, Password }))
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        await scope.ServiceProvider.GetRequiredService<OperatorIdentityDb>().Entry(user).ReloadAsync(Token);
        Assert.Equal(stamp, user.SecurityStamp);
        Assert.True((await users.SetLockoutEndDateAsync(user, null)).Succeeded);
        using (var denied = await old.GetAsync("/api/auth/me", Token)) Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        using var current = await env.LoginAsync();
        await scope.ServiceProvider.GetRequiredService<OperatorIdentityDb>().Entry(user).ReloadAsync(Token);
        Assert.True((await users.RemoveFromRoleAsync(user, "Operator")).Succeeded);
        using var revoked = await current.GetAsync("/api/auth/me", Token);
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
    }

    [Fact]
    public async Task LogoutQueuedBeforeSensitiveWritePreventsTheWrite()
    {
        await using var env = new OperatorTestEnvironment();
        await env.StartAsync();
        using var logout = await env.LoginAsync();
        using var writer = await env.LoginAsync();
        await using var blocker = new NpgsqlConnection(env.IdentityConnection);
        await blocker.OpenAsync(Token);
        await using var transaction = await blocker.BeginTransactionAsync(Token);
        await using (var lockRow = new NpgsqlCommand("SELECT 1 FROM \"AspNetUsers\" WHERE \"Id\"=@id FOR UPDATE", blocker, transaction))
        {
            lockRow.Parameters.AddWithValue("id", env.Actor);
            Assert.Equal(1, await lockRow.ExecuteScalarAsync(Token));
        }
        var revoke = Post(logout, "/api/auth/logout", new { });
        await WaitForBlockerAsync(env.IdentityConnection, blocker.ProcessID, 1);
        var write = Post(writer, "/api/subscription/periods", new { id = Guid.NewGuid(), startsOn = "2031-01-01", dueOn = "2031-01-01", amountTry = "100.00" });
        await WaitForBlockerAsync(env.IdentityConnection, blocker.ProcessID, 2);
        await transaction.CommitAsync(Token);
        using var revoked = await revoke;
        using var rejected = await write;
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        await using var target = new NpgsqlConnection(env.TargetConnection);
        await target.OpenAsync(Token);
        await using var count = new NpgsqlCommand("SELECT count(*) FROM \"SubscriptionPeriods\"", target);
        Assert.Equal(0L, await count.ExecuteScalarAsync(Token));
    }

    private static async Task WaitForBlockerAsync(string connection, int pid, int expected)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync(Token);
        using var bounds = CancellationTokenSource.CreateLinkedTokenSource(Token);
        bounds.CancelAfter(TimeSpan.FromSeconds(4));
        await using var query = new NpgsqlCommand("""
            WITH RECURSIVE waiting(pid) AS (
                SELECT @pid UNION SELECT a.pid FROM pg_stat_activity a JOIN waiting w ON w.pid = ANY(pg_blocking_pids(a.pid))
            ) SELECT count(*) FROM waiting WHERE pid<>@pid
            """, db);
        query.Parameters.AddWithValue("pid", pid);
        while ((long)(await query.ExecuteScalarAsync(bounds.Token) ?? 0L) < expected)
            await Task.Delay(25, bounds.Token);
    }

    [Fact]
    public async Task ManualRecoveryIsAuditedAndCanBeRedeemedOnlyOnce()
    {
        await using var env = new OperatorTestEnvironment();
        await env.StartAsync();
        using var old = await env.LoginAsync();
        var op = Guid.NewGuid();
        var code = new string('A', 64);
        const string newPassword = "Recovered!Operator123";
        await using var scope = env.App.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<OperatorIdentityDb>();
        Assert.False(await OperatorManualRecovery.ApplyAsync(services, Guid.NewGuid(), op, true, code, null, Token));
        Assert.True(await OperatorManualRecovery.ApplyAsync(services, env.Actor, op, true, code, null, Token));
        Assert.False(await OperatorManualRecovery.ApplyAsync(services, env.Actor, op, true, code, null, Token));
        using (var denied = await old.GetAsync("/api/auth/me", Token)) Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Assert.False(await OperatorManualRecovery.ApplyAsync(services, env.Actor, op, false, new string('B', 64), newPassword, Token));
        Assert.True(await OperatorManualRecovery.ApplyAsync(services, env.Actor, op, false, code, newPassword, Token));
        Assert.False(await OperatorManualRecovery.ApplyAsync(services, env.Actor, op, false, code, newPassword, Token));
        var audit = await db.Set<IdentityUserToken<Guid>>().AsNoTracking().SingleAsync(row => row.Name.StartsWith("recovery:audit:"), Token);
        Assert.Contains("|completed:", audit.Value);
        Assert.DoesNotContain(code, audit.Value ?? "");
        using var fresh = env.App.CreateClient();
        using var login = await Post(fresh, "/api/auth/login", new { Email, Password = newPassword });
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        using var deniedLedger = await fresh.GetAsync("/api/subscription", Token);
        Assert.Equal(HttpStatusCode.Forbidden, deniedLedger.StatusCode);
    }
}
