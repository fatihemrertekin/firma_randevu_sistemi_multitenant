using System.Security.Cryptography;
using System.Text;
using Server.Infrastructure;

namespace Server.Features.Scheduling;

internal sealed class PublicBookingQuotaKeys
{
    internal const string FileName = "booking-quota-keys";
    private readonly Key current;
    private readonly Key? previous;

    internal PublicBookingQuotaKeys(byte[] active, byte[]? retired = null)
    {
        if (active.Length != 32 || retired is not null && (retired.Length != 32 ||
            CryptographicOperations.FixedTimeEquals(active, retired))) throw new PublicBookingQuotaKeyException();
        current = new(active);
        previous = retired is null ? null : new(retired);
    }

    internal static PublicBookingQuotaKeys Load(string directory, bool requireExisting)
    {
        try
        {
            var path = Path.Combine(directory, FileName);
            if (requireExisting)
            {
                if (!OperatingSystem.IsLinux()) throw new PublicBookingQuotaKeyException();
                path = StagingFiles.PrivateFile(directory, FileName);
            }
            else if (!File.Exists(path))
            {
                var temporary = Path.Combine(directory, $"{FileName}-{Guid.NewGuid():N}.tmp");
                try
                {
                    var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
                    if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                    using (var file = new FileStream(temporary, options))
                    {
                        file.Write(Encoding.ASCII.GetBytes(Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32))));
                        file.Flush(flushToDisk: true);
                    }
                    try { File.Move(temporary, path); }
                    catch (IOException) when (File.Exists(path)) { }
                }
                finally { File.Delete(temporary); }
            }
            var info = new FileInfo(path);
            if (!info.Exists || info.LinkTarget is not null || info.Length > 132 ||
                info.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new PublicBookingQuotaKeyException();
            var contents = Encoding.ASCII.GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n", StringComparison.Ordinal);
            if (contents.EndsWith('\n')) contents = contents[..^1];
            var lines = contents.Split('\n');
            if (lines.Length is < 1 or > 2 || lines.Any(line => line.Length != 64 || !line.All(char.IsAsciiHexDigitLower)))
                throw new PublicBookingQuotaKeyException();
            return new(Convert.FromHexString(lines[0]), lines.Length == 2 ? Convert.FromHexString(lines[1]) : null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            throw new PublicBookingQuotaKeyException();
        }
    }

    internal Entry Create(Guid tenant, string phone, string ip, string? session = null) => current.Hash(tenant, phone, ip, session);

    internal Entry? Previous(Guid tenant, string phone, string ip, string? session = null) => previous?.Hash(tenant, phone, ip, session);

    internal OtpProof Otp(Guid tenant, string phone, string session) => current.Otp(tenant, phone, session);

    internal OtpProof? PreviousOtp(Guid tenant, string phone, string session) => previous?.Otp(tenant, phone, session);

    internal readonly record struct Entry(string KeyId, string Phone, string Ip, string? Session);

    internal readonly record struct OtpProof(string KeyId, string Phone, string Session);

    internal string OtpCode(Guid tenant, Guid requestKey, Guid sendId, string code, bool retired, string purpose = PublicBookingOtp.Booking) =>
        (retired ? previous ?? throw new PublicBookingQuotaKeyException() : current).OtpCode(tenant, requestKey, sendId, code, purpose);

    private sealed class Key(byte[] bytes)
    {
        internal Entry Hash(Guid tenant, string phone, string ip, string? session)
        {
            var id = Digest(bytes, $"key-id\n{tenant:N}")[..32];
            return new(id, id + Digest(bytes, $"phone\n{tenant:N}\n{phone}")[..32],
                Digest(bytes, $"ip\n{tenant:N}\n{ip}"),
                session is null ? null : Digest(bytes, $"session\n{tenant:N}\n{session}"));
        }

        internal OtpProof Otp(Guid tenant, string phone, string session)
        {
            var id = Digest(bytes, $"otp-key-id\n{tenant:N}")[..32];
            return new(id, id + Digest(bytes, $"otp-phone\n{tenant:N}\n{phone}")[..32],
                Digest(bytes, $"otp-session\n{tenant:N}\n{session}"));
        }

        internal string OtpCode(Guid tenant, Guid requestKey, Guid sendId, string code, string purpose) =>
            Digest(bytes, $"{(purpose == PublicBookingOtp.Booking ? "otp-code" : "lookup-otp-code")}\n{tenant:N}\n{requestKey:N}\n{sendId:N}\n{code}");

        private static string Digest(byte[] key, string value) => Convert.ToHexString(HMACSHA256.HashData(key,
            Encoding.UTF8.GetBytes($"FirmaRandevu.PublicBookingQuota.v1\n{value}")));
    }
}

internal sealed class PublicBookingQuotaKeyException() : Exception("Rezervasyon kotası anahtarı doğrulanamadı.");
