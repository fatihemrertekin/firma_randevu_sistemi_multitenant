using System.Runtime.Versioning;
using System.Security.Cryptography.X509Certificates;

namespace Server.Infrastructure;

[SupportedOSPlatform("linux")]
public static class StagingFiles
{
    public static string PrivateDirectory(string? value)
    {
        if (string.IsNullOrEmpty(value) || !Path.IsPathFullyQualified(value) || Path.GetFullPath(value) != value ||
            value == "/")
            throw new InvalidOperationException("STG01 mutlak özel dizin gerektirir.");
        ProvisionedTenantCredential.CheckPrivateDirectory(value);
        return value;
    }

    public static string PrivateFile(string root, string name)
    {
        if (Path.GetFileName(name) != name || name is "." or "..")
            throw new InvalidOperationException("STG01 beklenen dosya adı gerekli.");
        var file = new FileInfo(Path.Combine(root, name));
        const UnixFileMode allowed = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        if (!file.Exists || file.LinkTarget is not null || file.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
            (File.GetUnixFileMode(file.FullName) & ~allowed) != 0)
            throw new InvalidOperationException("STG01 secret dosyası özel ve bağlantısız olmalı.");
        return file.FullName;
    }

    public static string ReadPassword(string root, string name)
    {
        var path = PrivateFile(root, name);
        var password = new FileInfo(path).Length <= 66 ? File.ReadAllText(path).TrimEnd('\r', '\n') : "";
        return password.Length == 64 && password.All(char.IsAsciiHexDigitLower)
            ? password : throw new InvalidOperationException("STG01 secret biçimi geçersiz.");
    }

    public static X509Certificate2 ReadProtectionCertificate(string root)
    {
        var certificate = X509Certificate2.CreateFromPemFile(PrivateFile(root, "protection.crt"), PrivateFile(root, "protection.key"));
        using var rsa = certificate.GetRSAPrivateKey();
        if (rsa is not null && rsa.KeySize >= 2048 && DateTime.UtcNow >= certificate.NotBefore.ToUniversalTime() &&
            DateTime.UtcNow < certificate.NotAfter.ToUniversalTime())
            return certificate;
        certificate.Dispose();
        throw new InvalidOperationException("STG01 Data Protection sertifikası geçersiz.");
    }
}
