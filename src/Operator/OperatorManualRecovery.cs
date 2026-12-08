using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Server.Infrastructure;

namespace SubscriptionOperator;

internal static class OperatorManualRecovery
{
    private const string Permit = "recovery:permit";

    internal static async Task<int> RunAsync(string[] args)
    {
        if (!OperatingSystem.IsLinux() || args is not [_, "issue" or "complete", var account, var operation, var expectedAddress] ||
            !Guid.TryParseExact(account, "D", out var userId) || userId == Guid.Empty ||
            !Guid.TryParseExact(operation, "D", out var operationId) || operationId == Guid.Empty ||
            !IPAddress.TryParse(expectedAddress, out var address)) return 1;

        var issue = args[1] == "issue";
        var handoff = $"/tmp/mt09a-operator-{operationId:N}.grant";
        var created = false;
        var delivered = false;
        try
        {
            await using var app = OperatorProgram.Build([]);
            if (app.Configuration["Operator:Mode"] != ProductionRuntime.Mode ||
                app.Configuration["MultiTenantProduction:IdentityAddress"] is not { } configured ||
                !IPAddress.TryParse(configured, out var pinned) || !address.Equals(pinned)) return 1;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await using var scope = app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<OperatorIdentityDb>();
            await db.Database.OpenConnectionAsync(timeout.Token);
            if (await DatabaseInstance.ReadAsync(db, "app.operator_identity", timeout.Token) != ProductionRuntime.OperatorMarker ||
                !await OperatorIdentity.VerifyProductionRoleAsync(db, address.ToString(), timeout.Token)) return 1;

            var code = issue ? Convert.ToHexString(RandomNumberGenerator.GetBytes(32)) :
                Console.IsInputRedirected ? await Console.In.ReadLineAsync(timeout.Token) : null;
            if (code is not { Length: 64 } || !code.All(char.IsAsciiHexDigitUpper)) return 1;
            var password = issue ? null : await Console.In.ReadLineAsync(timeout.Token);
            if (!issue && password is not { Length: >= 12 and <= 1024 }) return 1;

            await using var output = issue ? new FileStream(handoff, new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
            }) : null;
            created = issue;
            if (!await ApplyAsync(scope.ServiceProvider, userId, operationId, issue, code, password, timeout.Token)) return 1;
            if (output is not null)
            {
                await output.WriteAsync(Encoding.ASCII.GetBytes(code + "\n"), timeout.Token);
                output.Flush(flushToDisk: true);
                delivered = true;
            }
            Console.WriteLine(issue ? "Operatör kurtarma teslimi hazır." : "Operatör parolası yenilendi. Yeni MFA kaydı gerekli.");
            return 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or
            Npgsql.NpgsqlException or DbUpdateException or OperationCanceledException)
        {
            Console.Error.WriteLine("Operatör kurtarma tamamlanamadı. İşlem kimliğini yetkili ortamda doğrulayın.");
            return 1;
        }
        finally
        {
            if (created && !delivered) try { File.Delete(handoff); } catch (IOException) { }
        }
    }

    internal static Task<bool> ApplyAsync(IServiceProvider services, Guid userId, Guid operation, bool issue, string code,
        string? password, CancellationToken token)
    {
        var db = services.GetRequiredService<OperatorIdentityDb>();
        var users = services.GetRequiredService<UserManager<OperatorUser>>();
        var sessions = services.GetRequiredService<OperatorSessions>();
        var clock = services.GetRequiredService<TimeProvider>();
        return sessions.WithUserAsync(userId, false, async (user, cancellation) =>
        {
            if (!user.EmailConfirmed || !await users.IsInRoleAsync(user, "Operator")) return false;
            var tokens = db.Set<IdentityUserToken<Guid>>();
            var scope = tokens.Where(row => row.UserId == user.Id && row.LoginProvider == OperatorSessions.Provider);
            var audit = "recovery:audit:" + operation.ToString("N");
            var record = await scope.SingleOrDefaultAsync(row => row.Name == audit, cancellation);
            var permit = await scope.SingleOrDefaultAsync(row => row.Name == Permit, cancellation);
            var now = clock.GetUtcNow();
            var hash = SHA256.HashData(Encoding.ASCII.GetBytes(code));
            if (issue)
            {
                if (record is not null) return false;
                // Retire every previous credential and pending challenge on the same locked account.
                db.ChangeTracker.Clear();
                db.Attach(user);
                await tokens.Where(row => row.UserId == user.Id && !(row.LoginProvider == OperatorSessions.Provider &&
                    row.Name.StartsWith("recovery:audit:"))).ExecuteDeleteAsync(cancellation);
                user.PasswordHash = null;
                user.TwoFactorEnabled = false;
                user.LockoutEnabled = true;
                user.LockoutEnd = DateTimeOffset.MaxValue;
                user.AccessFailedCount = 0;
                await sessions.InvalidateAsync(user, cancellation);
                tokens.Add(new IdentityUserToken<Guid>
                {
                    UserId = user.Id,
                    LoginProvider = OperatorSessions.Provider,
                    Name = Permit,
                    Value = $"{operation:N}:{now.AddMinutes(15).ToUnixTimeSeconds()}:{Convert.ToHexString(hash)}"
                });
                tokens.Add(new IdentityUserToken<Guid>
                {
                    UserId = user.Id,
                    LoginProvider = OperatorSessions.Provider,
                    Name = audit,
                    Value = "issued:" + now.ToString("O", CultureInfo.InvariantCulture)
                });
            }
            else
            {
                if (password is null || user.PasswordHash is not null || user.TwoFactorEnabled || !user.LockoutEnabled ||
                    user.LockoutEnd is not { } locked || locked <= now || record?.Value?.StartsWith("issued:", StringComparison.Ordinal) != true ||
                    permit?.Value?.Split(':') is not [var expected, var expiry, var digest] || expected != operation.ToString("N") ||
                    !long.TryParse(expiry, NumberStyles.None, CultureInfo.InvariantCulture, out var deadline) || deadline <= now.ToUnixTimeSeconds() ||
                    digest.Length != 64 || !digest.All(char.IsAsciiHexDigitUpper) ||
                    !CryptographicOperations.FixedTimeEquals(hash, Convert.FromHexString(digest))) return false;
                if (!(await users.AddPasswordAsync(user, password)).Succeeded) return false;
                user.LockoutEnd = null;
                await sessions.InvalidateAsync(user, cancellation);
                tokens.Remove(permit);
                record.Value += "|completed:" + now.ToString("O", CultureInfo.InvariantCulture);
            }
            await db.SaveChangesAsync(cancellation);
            return true;
        }, token);
    }
}
