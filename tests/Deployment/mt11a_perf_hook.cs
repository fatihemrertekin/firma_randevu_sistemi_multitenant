using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;

// Loaded only by the isolated Compose fixture. Output is limited to known stages and durations.
public static class StartupHook
{
    private const string Gate = "/run/staging-config/perf-window";
    private static readonly ConcurrentDictionary<string, ConcurrentQueue<double>> Samples = new();
    private static readonly HashSet<string> Stages =
    [
        "http.total", "admission.global", "admission.tenant", "platform.acquire", "platform.physical_open",
        "platform.marker_role", "platform.history", "platform.batch_proof", "platform.routing", "routing.revalidate",
        "tenant.open", "tenant.marker_role", "tenant.history", "tenant.advisory_lock", "tenant.close", "platform.close",
        "session.validate", "ef.command", "worker.discovery", "worker.batch"
    ];
    private static readonly MeterListener Listener = new();
    private static readonly ActivityListener Physical = new();
    private static volatile bool collecting;

    public static void Initialize()
    {
        Listener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == "FirmaRandevu.TenantRouting" && instrument.Name == "firma.tenant.stage.duration")
                listener.EnableMeasurementEvents(instrument);
        };
        Listener.SetMeasurementEventCallback<double>((_, value, tags, _) =>
        {
            if (collecting && tags.Length == 1 && tags[0].Key == "stage" && tags[0].Value is string stage && Stages.Contains(stage))
                Add(stage, value);
        });
        Listener.Start();
        Physical.ShouldListenTo = source => source.Name == "Npgsql";
        Physical.Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData;
        Physical.ActivityStopped = span =>
        {
            if (!collecting) return;
            if (span.DisplayName == "CONNECT firma_randevu_mt_platform") Add("driver.platform_physical", span.Duration.TotalMilliseconds);
            else if (span.DisplayName.StartsWith("CONNECT firma_randevu_mt_tenant_", StringComparison.Ordinal))
                Add("driver.tenant_physical", span.Duration.TotalMilliseconds);
        };
        ActivitySource.AddActivityListener(Physical);
        _ = WatchAsync();
    }

    private static async Task WatchAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
        while (await timer.WaitForNextTickAsync())
        {
            var active = File.Exists(Gate);
            if (active == collecting) continue;
            collecting = active;
            if (active) continue;
            var summary = Samples.ToDictionary(sample => sample.Key, sample => Summarize(sample.Value.ToArray()));
            Samples.Clear();
            Console.WriteLine("MT11A_PERF " + JsonSerializer.Serialize(summary));
        }
    }

    private static void Add(string stage, double value)
    {
        var values = Samples.GetOrAdd(stage, _ => new());
        if (values.Count < 16384) values.Enqueue(value);
    }

    private static object Summarize(double[] values)
    {
        Array.Sort(values);
        double At(double fraction) => values.Length == 0 ? 0 : values[(int)Math.Ceiling(values.Length * fraction) - 1];
        return new { count = values.Length, p50 = At(.50), p95 = At(.95), p99 = At(.99) };
    }
}
