#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false
#:property NuGetAudit=false
#:property RestoreSources=$(MSBuildSDKsPath)
#:property RestorePackagesWithLockFile=false

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

// This file-based local tool has no HTTP host or product startup.
var staging = OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("FIRMA_STG01_OPERATIONS") == "1";
var production = staging && Environment.GetEnvironmentVariable("FIRMA_MT12B_RECOVERY") == "1";
if (!staging && (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("FIRMA_MT08A_LOCAL") != "1"))
    return 2;

var input = JsonSerializer.Deserialize<ProofInput>(
    Console.In.ReadToEnd(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
var purpose = "FirmaRandevu.MT08A.SyntheticContinuity.v1";
var applications = new Dictionary<string, string>
{
    ["tenant"] = $"FirmaRandevu.MT04B.Tenant.{input.Tenant:D}",
    ["panel"] = "FirmaRandevu.MT04B.Panel.Csrf",
    ["operator"] = production ? "subscription-operator:firma-randevu-production-operator" :
        staging ? "subscription-operator:firma-randevu-staging-operator" : "subscription-operator:firma-randevu-mt-operator",
};
if (production && input.Tenant == Guid.Empty)
    foreach (var scope in applications.Keys.Where(scope => !input.Rings.ContainsKey(scope)).ToArray())
        applications.Remove(scope);
var expectedRoot = new DirectoryInfo(Path.GetFullPath(input.Root));
var repository = expectedRoot.Parent?.Parent?.Parent;
if (staging ? expectedRoot.Name != "backup" || input.Certificates is null :
    repository?.Name != "firma_randevu_sistemi_multitenant" ||
    Path.Combine(repository.FullName, ".local", "mt", "mt08a") != expectedRoot.FullName)
    return 2;
for (var current = expectedRoot; current is not null; current = current.Parent)
    if (!current.Exists || current.Attributes.HasFlag(FileAttributes.ReparsePoint))
        return 2;

var proofDirectory = expectedRoot.CreateSubdirectory("keys-proof-" + Guid.NewGuid().ToString("N"));
var created = new List<FileInfo>();
var directories = new List<DirectoryInfo>();
static X509Certificate2 ReadCertificate(string path)
{
    var signed = Path.Combine(path, "protection.crt");
    var key = Path.Combine(path, "protection.key");
    foreach (var name in new[] { signed, key })
    {
        var file = new FileInfo(name);
        if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
            OperatingSystem.IsLinux() && (File.GetUnixFileMode(name) & ~(UnixFileMode.UserRead | UnixFileMode.UserWrite)) != 0)
            throw new CryptographicException();
    }
    return X509Certificate2.CreateFromPemFile(signed, key);
}
try
{
    using var appCertificate = staging ? ReadCertificate(input.Certificates!["app"]) : null;
    using var operatorCertificate = staging ? ReadCertificate(input.Certificates!["operator"]) : null;
    if (staging && appCertificate!.Thumbprint == operatorCertificate!.Thumbprint) return 2;
    IDataProtector Protector(DirectoryInfo location, string application) =>
        DataProtectionProvider.Create(location, builder =>
        {
            builder.SetApplicationName(application).DisableAutomaticKeyGeneration();
            var certificate = application == applications.GetValueOrDefault("operator") ? operatorCertificate : appCertificate;
            if (certificate is not null) builder.UnprotectKeysWithAnyCertificate(certificate);
        }).CreateProtector(purpose);

    var loaded = new Dictionary<string, IDataProtector>();
    DirectoryInfo? tenantDirectory = null;
    foreach (var (scope, application) in applications)
    {
        var location = proofDirectory.CreateSubdirectory(scope);
        directories.Add(location);
        if (scope == "tenant") tenantDirectory = location;
        foreach (var (name, contents) in input.Rings[scope])
        {
            if (Path.GetFileName(name) != name || !name.EndsWith(".xml", StringComparison.Ordinal))
                return 2;
            var path = new FileInfo(Path.Combine(location.FullName, name));
            using var output = path.Open(FileMode.CreateNew, FileAccess.Write, FileShare.None);
            created.Add(path);
            output.Write(Convert.FromBase64String(contents));
        }
        loaded.Add(scope, Protector(location, application));
    }

    var challenge = $"mt08a:{input.Tenant:D}";
    if (input.Samples is null)
    {
        Console.WriteLine(JsonSerializer.Serialize(
            loaded.ToDictionary(entry => entry.Key, entry => entry.Value.Protect(challenge))));
    }
    else
    {
        static bool Rejects(IDataProtector protector, string sample)
        {
            try { _ = protector.Unprotect(sample); return false; }
            catch (CryptographicException) { return true; }
        }

        var results = loaded.ToDictionary(entry => entry.Key,
            entry => entry.Value.Unprotect(input.Samples[entry.Key]) == challenge);
        if (tenantDirectory is not null)
        {
            var otherApplication = $"FirmaRandevu.MT04B.Tenant.{Guid.NewGuid():D}";
            var differentTenant = Protector(tenantDirectory, otherApplication);
            var otherRing = proofDirectory.CreateSubdirectory("other-tenant");
            directories.Add(otherRing);
            try
            {
                var otherProvider = DataProtectionProvider.Create(otherRing, builder =>
                {
                    builder.SetApplicationName(otherApplication);
                    if (OperatingSystem.IsWindows()) builder.ProtectKeysWithDpapi();
                    if (appCertificate is not null) builder.ProtectKeysWithCertificate(appCertificate);
                });
                _ = otherProvider.CreateProtector(purpose).Protect("other synthetic tenant");
            }
            finally
            {
                created.AddRange(otherRing.EnumerateFiles("key-*.xml"));
            }
            results["wrongTenant"] = Rejects(differentTenant, input.Samples["tenant"]) &&
                Rejects(Protector(otherRing, applications["tenant"]), input.Samples["tenant"]);
        }
        results["crossScope"] = loaded.Count > 1 && loaded.All(entry => input.Samples
            .Where(sample => sample.Key != entry.Key)
            .All(sample => Rejects(entry.Value, sample.Value)));
        Console.WriteLine(JsonSerializer.Serialize(results));
    }
    return 0;
}
finally
{
    foreach (var file in created) file.Delete();
    foreach (var directory in directories) directory.Delete();
    proofDirectory.Delete();
}

internal sealed record ProofInput(Guid Tenant, string Root, Dictionary<string, string>? Samples,
    Dictionary<string, Dictionary<string, string>> Rings, Dictionary<string, string>? Certificates);
