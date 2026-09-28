using System.Text.Json;
using CFDServiceBlackbox.Configuration;
using CFDServiceBlackbox.Observability;

namespace CFDServiceBlackbox.Tests;

public sealed class LocalAvailabilityMonitorTests
{
    [Fact]
    public void Options_default_to_disabled_with_fifteen_minute_interval()
    {
        var options = new BlackboxOptions();
        Assert.False(options.LocalAvailabilityMonitorEnabled);
        Assert.Equal(900, options.LocalAvailabilityMonitorIntervalSeconds);

        options.LocalAvailabilityMonitorIntervalSeconds = 1;
        options.Normalize();
        Assert.Equal(60, options.LocalAvailabilityMonitorIntervalSeconds);
        options.LocalAvailabilityMonitorIntervalSeconds = 100_000;
        options.Normalize();
        Assert.Equal(86_400, options.LocalAvailabilityMonitorIntervalSeconds);
    }

    [Fact]
    public async Task Store_persists_local_observation_separately_from_blackbox_runs()
    {
        var root = Path.Combine(Path.GetTempPath(), "cfd-local-availability-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var runtimeRoot = Path.Combine(root, "blackbox-runs");
            var snapshotPath = Path.Combine(root, "availability-monitor", "snapshots.jsonl");
            var store = new LocalAvailabilitySnapshotStore(runtimeRoot);
            await store.InitializeAsync();
            var snapshot = new LocalAvailabilitySnapshot
            {
                ObservedAtUtc = DateTimeOffset.UtcNow,
                Liveness = "live",
                Readiness = "ready",
                Status = "READY",
                TargetAccessed = false,
                RunCreated = false,
                BusinessPassWritten = false
            };

            await store.AppendAsync(snapshot);
            var lines = await File.ReadAllLinesAsync(snapshotPath);
            var latest = JsonSerializer.Deserialize<LocalAvailabilitySnapshot>(Assert.Single(lines));

            Assert.NotNull(latest);
            Assert.Equal(snapshot.ObservedAtUtc, latest!.ObservedAtUtc);
            Assert.Equal("ready", latest.Readiness);
            Assert.False(latest.TargetAccessed);
            Assert.False(latest.RunCreated);
            Assert.False(latest.BusinessPassWritten);
            Assert.True(File.Exists(snapshotPath));
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
            catch { }
        }
    }

    [Fact]
    public void Availability_probe_metrics_are_operational_only()
    {
        var metrics = new OperationalMetrics();
        metrics.RecordAvailabilityProbe(true);
        metrics.RecordAvailabilityProbe(false);

        var snapshot = metrics.Snapshot();
        Assert.Equal(2, snapshot.AvailabilityProbeCount);
        Assert.Equal(1, snapshot.AvailabilityProbeFailureCount);
        Assert.Equal(0, snapshot.RequestCount);
        Assert.Equal(0, snapshot.RunStartedCount);
    }
}
