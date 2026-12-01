using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Npgsql;
using Server.Infrastructure;

namespace Server.Tests.Support;

internal sealed record MtTemporaryPostgres(string Run, string Container, string ImageId, int PgPort)
{
    internal void VerifyDockerTarget(string inspected, string binding)
    {
        if (!Guid.TryParseExact(Run, "N", out var run) || run == Guid.Empty || Run != run.ToString("N") ||
            !Regex.IsMatch(Container, "^[0-9a-f]{64}$") || !Regex.IsMatch(ImageId, "^sha256:[0-9a-f]{64}$") ||
            PgPort is < 1024 or > 65535 or 8080 or 9080 or 9092 or 56432 ||
            inspected != $"/fr-mt05a-db-{Run}|{ImageId}|{Run}|fr-mt05a-{Run}|true|false|rw,nosuid,nodev,size=384m|0" ||
            binding != $"127.0.0.1:{PgPort}")
            throw new InvalidOperationException("MT acceptance requires an owned disposable PostgreSQL fixture.");
    }

    internal async Task VerifyAsync(TenantEndpoint endpoint, CancellationToken token)
    {
        // Validate the selector before invoking Docker. The context is explicitly pinned to the local Linux engine.
        VerifyDockerTarget($"/fr-mt05a-db-{Run}|{ImageId}|{Run}|fr-mt05a-{Run}|true|false|rw,nosuid,nodev,size=384m|0",
            $"127.0.0.1:{PgPort}");
        var engine = await DockerAsync(["context", "inspect", "desktop-linux", "--format", "{{.Endpoints.docker.Host}}"], null, token);
        if (!OperatingSystem.IsWindows() || engine != "npipe:////./pipe/dockerDesktopLinuxEngine")
            throw new InvalidOperationException("MT acceptance requires the local Docker Desktop Linux engine.");
        const string format = """{{.Name}}|{{.Image}}|{{index .Config.Labels "tr.firmarandevu.mt05a-run"}}|{{.HostConfig.NetworkMode}}|{{.HostConfig.AutoRemove}}|{{.HostConfig.Privileged}}|{{index .HostConfig.Tmpfs "/var/lib/postgresql"}}|{{len .HostConfig.Binds}}""";
        var proof = await DockerAsync(["inspect", "--format", format, Container], null, token);
        var binding = await DockerAsync(["port", Container, "5432/tcp"], null, token);
        VerifyDockerTarget(proof, binding);
        var address = await DockerAsync(["inspect", "--format", "{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}", Container], null, token);
        if (endpoint.LoopbackPort != PgPort || endpoint.ServerAddress != address)
            throw new InvalidOperationException("MT fixture PostgreSQL endpoint does not match its container.");
    }

    internal Task<string> ExecuteSqlAsync(string database, string sql, CancellationToken token) =>
        DockerAsync(["exec", "-i", Container, "psql", "-X", "-qAt", "-U", "postgres", "-d", database,
            "-v", "ON_ERROR_STOP=1", "-v", "VERBOSITY=sqlstate"], sql, token);

    private static async Task<string> DockerAsync(string[] arguments, string? input, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        var processInfo = new ProcessStartInfo("docker")
        {
            UseShellExecute = false,
            RedirectStandardInput = input is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = input is null ? null : new UTF8Encoding(false)
        };
        processInfo.ArgumentList.Add("--context");
        processInfo.ArgumentList.Add("desktop-linux");
        foreach (var argument in arguments) processInfo.ArgumentList.Add(argument);
        using var process = Process.Start(processInfo) ?? throw new InvalidOperationException("Docker fixture verification could not start.");
        var output = process.StandardOutput.ReadToEndAsync(deadline.Token);
        var error = process.StandardError.ReadToEndAsync(deadline.Token);
        try
        {
            if (input is not null)
            {
                await process.StandardInput.WriteLineAsync(input.AsMemory(), deadline.Token);
                process.StandardInput.Close();
            }
            await process.WaitForExitAsync(deadline.Token);
            _ = await error;
            if (process.ExitCode != 0) throw new InvalidOperationException("Docker fixture verification or SQL failed.");
            return (await output).Trim();
        }
        finally { if (!process.HasExited) process.Kill(entireProcessTree: true); }
    }
}
