using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Server.Infrastructure;

internal sealed class TenantPerformance(bool enabled)
{
    internal const string ConfigurationKey = "TenantRouting:PerformanceMetrics";
    internal const string MeterName = "FirmaRandevu.TenantRouting";
    private static readonly Meter Meter = new(MeterName);
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>(
        "firma.tenant.stage.duration", "ms", "Time spent in a tenant processing stage");
    internal static TenantPerformance Disabled { get; } = new(false);

    internal Timing Measure(string stage) => enabled && Duration.Enabled ? new(stage) : default;

    internal void Record(string stage, double milliseconds)
    {
        if (enabled && Duration.Enabled) Write(stage, milliseconds);
    }

    private static void Write(string stage, double milliseconds) =>
        Duration.Record(milliseconds, new KeyValuePair<string, object?>("stage", stage));

    internal readonly struct Timing(string stage) : IDisposable
    {
        private readonly long start = Stopwatch.GetTimestamp();

        public void Dispose()
        {
            if (stage is not null) Write(stage, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
    }
}
