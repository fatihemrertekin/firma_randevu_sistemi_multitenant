using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using Server.Infrastructure;
using Xunit;

namespace Server.Tests;

public sealed class TenantProvisioningTests
{
    [Fact]
    public void ProvisionedCredentialIsReadAfterStartAndOnlyForTheExactTrustedTarget()
    {
        using var directory = new PrivateFixture();
        var id = Guid.NewGuid();
        var reference = $"mt07-{id:N}";
        var endpoint = new TenantEndpoint { LoopbackPort = 56432, ServerAddress = "172.23.0.2" };
        var correct = Credential(id, ProvisionedTenantCredential.LocalEndpoint);
        var settings = new TenantRoutingSettings
        {
            Platform = endpoint,
            PlatformPassword = Password(),
            Endpoints = new() { [ProvisionedTenantCredential.LocalEndpoint] = endpoint },
            Credentials = new() { [reference] = correct },
            ProvisionedCredentialsDirectory = directory.Path
        };
        Assert.Throws<TenantTargetException>(() => settings.ResolveCredential(id, reference));
        Assert.Null(settings.ResolveCredential(Guid.NewGuid(), reference));
        directory.Write(id, correct);
        Assert.Equal(id, settings.ResolveCredential(id, reference)?.TenantId);
        directory.Write(id, Credential(Guid.NewGuid(), ProvisionedTenantCredential.LocalEndpoint));
        Assert.Throws<TenantTargetException>(() => settings.ResolveCredential(id, reference));
        directory.Write(id, Credential(id, "other-endpoint"));
        Assert.Throws<TenantTargetException>(() => settings.ResolveCredential(id, reference));
        File.WriteAllText(System.IO.Path.Combine(directory.Path, $"{id:N}.json"), "{");
        Assert.Throws<TenantTargetException>(() => settings.ResolveCredential(id, reference));
    }

    [Fact]
    public void NamesComeFromTheImmutableIdAndFitThePostgresIdentifierLimit()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        foreach (var name in new[] { ProvisionedTenantCredential.Database(first), ProvisionedTenantCredential.Runtime(first),
                     ProvisionedTenantCredential.Owner(first), ProvisionedTenantCredential.Migrator(first) })
        {
            Assert.Matches("^[a-z][a-z0-9_]{0,62}$", name);
            Assert.EndsWith(first.ToString("N"), name);
        }
        Assert.NotEqual(ProvisionedTenantCredential.Database(first), ProvisionedTenantCredential.Database(second));
        Assert.Equal(49, TenantDatabaseVerification.TenantMigrations.Length);
        Assert.Equal("20261217134431_TenantPublicBookingOtp", TenantDatabaseVerification.TenantMigrations[^4]);
        Assert.Equal("20261218194451_TenantWhatsAppUtilityConsent", TenantDatabaseVerification.TenantMigrations[^3]);
        Assert.Equal("20261218223746_TenantWhatsAppStatusJobs", TenantDatabaseVerification.TenantMigrations[^2]);
        Assert.Equal("20261219210325_TenantWhatsAppRemainingEvents", TenantDatabaseVerification.TenantMigrations[^1]);
    }

    [Fact]
    public async Task ParallelAdmissionKeepsOneSlotSetPerTenantAndAProcessLimit()
    {
        var id = Guid.NewGuid();
        var created = 0;
        var resources = new TenantResources<SemaphoreSlim>(_ =>
        {
            Interlocked.Increment(ref created);
            return new SemaphoreSlim(4, 4);
        });
        var token = TestContext.Current.CancellationToken;
        var observed = await Task.WhenAll(Enumerable.Range(0, 32).Select(_ => Task.Run(() => resources.For(id), token)));
        Assert.Equal(1, created);
        Assert.All(observed, slot => Assert.Same(observed[0], slot));
        for (var index = 0; index < 4; index++) Assert.True(observed[index].Wait(0, token));
        Assert.False(observed[4].Wait(0, token));
        observed[0].Release(4);

        Parallel.For(1, TenantResources<SemaphoreSlim>.Limit, _ => resources.For(Guid.NewGuid()));
        Assert.Equal(TenantResources<SemaphoreSlim>.Limit, created);
        Assert.Throws<TenantTargetException>(() => resources.For(Guid.NewGuid()));
        Assert.Same(observed[0], resources.For(id));
    }

    private static TenantCredential Credential(Guid id, string endpoint) => new()
    {
        TenantId = id,
        Database = ProvisionedTenantCredential.Database(id),
        Role = ProvisionedTenantCredential.Runtime(id),
        EndpointReference = endpoint,
        Password = Password()
    };

    private static string Password() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

    private sealed class PrivateFixture : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("mt07-credential-");
        internal string Path => directory.FullName;

        internal PrivateFixture()
        {
            if (OperatingSystem.IsWindows()) MakePrivate(directory);
            else File.SetUnixFileMode(Path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        internal void Write(Guid id, TenantCredential credential)
        {
            var file = System.IO.Path.Combine(Path, $"{id:N}.json");
            File.WriteAllText(file, JsonSerializer.Serialize(credential));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        [SupportedOSPlatform("windows")]
        private static void MakePrivate(DirectoryInfo target)
        {
            using var identity = WindowsIdentity.GetCurrent();
            var user = identity.User!;
            var acl = new DirectorySecurity();
            acl.SetOwner(user);
            acl.SetAccessRuleProtection(true, false);
            acl.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            target.SetAccessControl(acl);
        }

        public void Dispose() => directory.Delete(recursive: true);
    }
}
