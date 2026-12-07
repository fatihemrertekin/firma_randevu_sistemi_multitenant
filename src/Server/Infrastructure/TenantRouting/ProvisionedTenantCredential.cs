using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace Server.Infrastructure;

internal static class ProvisionedTenantCredential
{
    internal static readonly Guid LocalServerId = Guid.Parse("3d010824-71b6-4d35-9258-eb166eca4e2a");
    internal const string LocalEndpoint = "mt-local";
    internal static string Database(Guid id) => $"firma_randevu_mt_tenant_{id:N}";
    internal static string Runtime(Guid id) => $"mt07_runtime_{id:N}";
    internal static string Owner(Guid id) => $"mt07_owner_{id:N}";
    internal static string Migrator(Guid id) => $"mt07_migrator_{id:N}";

    internal static TenantCredential Read(string root, Guid id, string endpointReference = LocalEndpoint)
    {
        try
        {
            CheckPrivateDirectory(root);
            var path = Path.Combine(root, $"{id:N}.json");
            var file = new FileInfo(path);
            if (!file.Exists || file.LinkTarget is not null || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new TenantTargetException();
            if (OperatingSystem.IsWindows()) VerifyAcl(file.GetAccessControl());
            else CheckUnixMode(path);
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length is < 1 or > 8192) throw new TenantTargetException();
            var credential = JsonSerializer.Deserialize<TenantCredential>(stream);
            if (credential is null || credential.TenantId != id || credential.Database != Database(id) ||
                credential.Role != Runtime(id) || credential.EndpointReference != endpointReference ||
                credential.Password is not { Length: 64 } password || !password.All(char.IsAsciiHexDigitLower))
                throw new TenantTargetException();
            return credential;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            throw new TenantTargetException();
        }
    }

    internal static void CheckPrivateDirectory(string path)
    {
        var directory = new DirectoryInfo(path);
        if (!directory.Exists) throw new TenantTargetException();
        for (var ancestor = directory; ancestor is not null; ancestor = ancestor.Parent)
            if (ancestor.LinkTarget is not null || ancestor.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new TenantTargetException();
        if (OperatingSystem.IsWindows()) VerifyAcl(directory.GetAccessControl());
        else CheckUnixMode(path);
    }

    [SupportedOSPlatform("windows")]
    private static void VerifyAcl(FileSystemSecurity acl)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = identity.User;
        if (principal is null || !principal.Equals(acl.GetOwner(typeof(SecurityIdentifier))) ||
            acl.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                .Any(rule => rule.AccessControlType == AccessControlType.Allow && !principal.Equals(rule.IdentityReference)))
            throw new TenantTargetException();
    }

    [UnsupportedOSPlatform("windows")]
    private static void CheckUnixMode(string path)
    {
        const UnixFileMode other = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
            UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
        if ((File.GetUnixFileMode(path) & other) != 0) throw new TenantTargetException();
    }
}
