using System.Text.Json;
using Server.Infrastructure;

namespace Server.Tests.Support;

internal sealed record MtLegacyRoutingFixture(string Run, string Container, string ImageId, TenantRoutingSettings Settings)
{
    internal MtTemporaryPostgres Postgres => new(Run, Container, ImageId, Settings.Platform.LoopbackPort);

    internal async Task VerifyRunAsync(CancellationToken token)
    {
        await Postgres.VerifyAsync(Settings.Platform, token);
        await VerifyRunMarkerAsync(token);
    }

    internal async Task VerifyRunMarkerAsync(CancellationToken token)
    {
        if (await Postgres.ExecuteSqlAsync("postgres", "SELECT current_setting('app.mt05c_fixture', true);", token) != Run)
            throw new InvalidOperationException("Routing fixture cluster marker does not match its run.");
    }

    internal static void RequireTarget(string run, string key, string database, string role)
    {
        var suffix = $"r{run[..28]}_{key}";
        if (database != $"firma_randevu_mt_tenant_{suffix}" || role != $"mt04_runtime_{suffix}")
            throw new InvalidOperationException("Legacy routing tests require per-run tenant databases and roles.");
    }

    internal static MtLegacyRoutingFixture Load()
    {
        var id = Environment.GetEnvironmentVariable("FIRMA_MT05C_ROUTING_RUN");
        if (!Guid.TryParseExact(id, "N", out var run) || run == Guid.Empty || id != run.ToString("N"))
            throw new InvalidOperationException("Run the disposable Routing acceptance scenario.");
        var path = Path.Combine(OperatorTestEnvironment.RepoRoot(), ".local", $"mt05a-{id}");
        ProvisionedTenantCredential.CheckPrivateDirectory(path);
        var manifest = Path.Combine(path, "legacy-routing.json");
        if (File.GetAttributes(manifest).HasFlag(FileAttributes.ReparsePoint) || new FileInfo(manifest).Length > 8192)
            throw new InvalidOperationException("Invalid routing fixture manifest.");
        var input = JsonSerializer.Deserialize<MtLegacyRoutingFixture>(File.ReadAllText(manifest))
            ?? throw new InvalidOperationException("Missing routing fixture manifest.");
        if (input.Run != id || input.Settings.Endpoints.Count != 1 || input.Settings.Credentials.Count != 2 ||
            !input.Settings.Endpoints.TryGetValue("mt-local", out var endpoint) ||
            endpoint.LoopbackPort != input.Settings.Platform.LoopbackPort || endpoint.ServerAddress != input.Settings.Platform.ServerAddress)
            throw new InvalidOperationException("Invalid routing fixture settings.");
        foreach (var key in new[] { "a", "b" })
        {
            var access = input.Settings.Credentials[$"mt04a-tenant-{key}"];
            RequireTarget(id, key, access.Database, access.Role);
            if (access.EndpointReference != "mt-local" || access.TenantId == Guid.Empty)
                throw new InvalidOperationException("Invalid routing fixture tenant.");
        }
        if (input.Settings.Credentials.Values.Select(x => x.TenantId).Distinct().Count() != 2)
            throw new InvalidOperationException("Routing fixture tenant identities must differ.");
        return input;
    }
}
