#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false
#:property NuGetAudit=false
#:property RestoreSources=$(MSBuildSDKsPath)
#:property RestorePackagesWithLockFile=false

using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

// This file-based local tool has no HTTP host or product startup.
if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("FIRMA_MT08A_LOCAL") != "1")
    return 2;

var input = JsonSerializer.Deserialize<ProofInput>(
    Console.In.ReadToEnd(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
var purpose = "FirmaRandevu.MT08A.SyntheticContinuity.v1";
var applications = new Dictionary<string, string>
{
    ["tenant"] = $"FirmaRandevu.MT04B.Tenant.{input.Tenant:D}",
    ["panel"] = "FirmaRandevu.MT04B.Panel.Csrf",
    ["operator"] = "subscription-operator:firma-randevu-mt-operator",
};
var expectedRoot = new DirectoryInfo(Path.GetFullPath(input.Root));
var repository = expectedRoot.Parent?.Parent?.Parent;
if (repository?.Name != "firma_randevu_sistemi_multitenant" ||
    Path.Combine(repository.FullName, ".local", "mt", "mt08a") != expectedRoot.FullName)
    return 2;
for (var current = expectedRoot; current is not null; current = current.Parent)
    if (!current.Exists || current.Attributes.HasFlag(FileAttributes.ReparsePoint))
        return 2;

var proofDirectory = expectedRoot.CreateSubdirectory("keys-proof-" + Guid.NewGuid().ToString("N"));
var created = new List<FileInfo>();
var directories = new List<DirectoryInfo>();
try
{
    IDataProtector Protector(DirectoryInfo location, string application) =>
        DataProtectionProvider.Create(location, builder => builder.SetApplicationName(application)
            .DisableAutomaticKeyGeneration()).CreateProtector(purpose);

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
        var otherApplication = $"FirmaRandevu.MT04B.Tenant.{Guid.NewGuid():D}";
        var differentTenant = Protector(tenantDirectory!, otherApplication);
        var otherRing = proofDirectory.CreateSubdirectory("other-tenant");
        directories.Add(otherRing);
        try
        {
            var otherProvider = DataProtectionProvider.Create(otherRing, builder =>
            {
                builder.SetApplicationName(otherApplication);
                if (OperatingSystem.IsWindows()) builder.ProtectKeysWithDpapi();
            });
            _ = otherProvider.CreateProtector(purpose).Protect("other synthetic tenant");
        }
        finally
        {
            created.AddRange(otherRing.EnumerateFiles("key-*.xml"));
        }
        results["wrongTenant"] = Rejects(differentTenant, input.Samples["tenant"]) &&
            Rejects(Protector(otherRing, applications["tenant"]), input.Samples["tenant"]);
        results["crossScope"] = loaded.All(entry => input.Samples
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
    Dictionary<string, Dictionary<string, string>> Rings);
