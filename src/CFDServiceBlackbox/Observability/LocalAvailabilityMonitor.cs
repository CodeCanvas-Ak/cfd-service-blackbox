using System.Text.Json;
using System.Text.Json.Serialization;
using CFDServiceBlackbox.Configuration;
using CFDServiceBlackbox.Storage;
using CFDServiceBlackbox.Security;

namespace CFDServiceBlackbox.Observability;

/// <summary>Redacted, local-only availability observation. This is not run evidence.</summary>
public sealed record LocalAvailabilitySnapshot
{
    [JsonPropertyName("observed_at_utc")] public DateTimeOffset ObservedAtUtc { get; init; }
    [JsonPropertyName("liveness")] public string Liveness { get; init; } = "live";
    [JsonPropertyName("readiness")] public string Readiness { get; init; } = "not_ready";
    [JsonPropertyName("status")] public string Status { get; init; } = "NOT_READY";
    [JsonPropertyName("target_accessed")] public bool TargetAccessed { get; init; }
    [JsonPropertyName("run_created")] public bool RunCreated { get; init; }
    [JsonPropertyName("business_pass_written")] public bool BusinessPassWritten { get; init; }
    [JsonPropertyName("error_code")] public string? ErrorCode { get; init; }
}

public interface ILocalAvailabilitySnapshotStore
{
    string RootDirectory { get; }
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task AppendAsync(LocalAvailabilitySnapshot snapshot, CancellationToken cancellationToken = default);
    Task<LocalAvailabilitySnapshot?> ReadLatestAsync(CancellationToken cancellationToken = default);
}

/// <summary>Stores operational observations separately from immutable black-box evidence.</summary>
public sealed class LocalAvailabilitySnapshotStore : ILocalAvailabilitySnapshotStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() }
    };
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _path;

    public LocalAvailabilitySnapshotStore(string runtimeRoot)
    {
        if (string.IsNullOrWhiteSpace(runtimeRoot))
            throw new ArgumentException("Runtime root is required.", nameof(runtimeRoot));
        // Keep observations outside runtime/blackbox-runs so they can never be
        // mistaken for run evidence or be served by the public evidence route.
        var fullRuntimeRoot = Path.GetFullPath(runtimeRoot);
        var parent = Directory.GetParent(fullRuntimeRoot)?.FullName ?? fullRuntimeRoot;
        RootDirectory = Path.Combine(parent, "availability-monitor");
        _path = Path.Combine(RootDirectory, "snapshots.jsonl");
    }

    public string RootDirectory { get; }

    public Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(RootDirectory);
        return Task.CompletedTask;
    }

    public async Task AppendAsync(LocalAvailabilitySnapshot snapshot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(RootDirectory);
            var json = JsonSerializer.Serialize(snapshot, JsonOptions);
            await File.AppendAllTextAsync(_path, json + Environment.NewLine, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    public async Task<LocalAvailabilitySnapshot?> ReadLatestAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_path)) return null;
        var latest = default(LocalAvailabilitySnapshot);
        foreach (var line in await File.ReadAllLinesAsync(_path, cancellationToken).ConfigureAwait(false))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try { latest = JsonSerializer.Deserialize<LocalAvailabilitySnapshot>(line, JsonOptions); }
            catch (JsonException) { return null; }
        }
        return latest;
    }
}

public sealed class LocalAvailabilityMonitorService(
    OperationalHealthService health,
    ILocalAvailabilitySnapshotStore store,
    TimeProvider? clock = null,
    OperationalMetrics? metrics = null,
    ILogger<LocalAvailabilityMonitorService>? logger = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<LocalAvailabilitySnapshot> ProbeAsync(CancellationToken cancellationToken = default)
    {
        var observedAt = _clock.GetUtcNow();
        try
        {
            var readiness = await health.ReadAsync(cancellationToken).ConfigureAwait(false);
            var snapshot = new LocalAvailabilitySnapshot
            {
                ObservedAtUtc = observedAt,
                Liveness = "live",
                Readiness = readiness.Ready ? "ready" : "not_ready",
                Status = readiness.ServiceState,
                TargetAccessed = false,
                RunCreated = false,
                BusinessPassWritten = false,
                ErrorCode = readiness.Ready ? null : readiness.RuntimeWarningCode ?? readiness.ScheduleSuspendedReason
            };
            metrics?.RecordAvailabilityProbe(readiness.Ready);
            await store.AppendAsync(snapshot, cancellationToken).ConfigureAwait(false);
            return snapshot;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            metrics?.RecordAvailabilityProbe(false);
            logger?.LogWarning(
                OperationalEventIds.AvailabilityProbeFailed,
                "Local availability probe failed. exception_type={ExceptionType} target_accessed={TargetAccessed} run_created={RunCreated}",
                BlackboxRedactor.FixedExceptionType(ex.GetType().Name), false, false);
            var snapshot = new LocalAvailabilitySnapshot
            {
                ObservedAtUtc = observedAt,
                Liveness = "live",
                Readiness = "not_ready",
                Status = "NOT_READY",
                TargetAccessed = false,
                RunCreated = false,
                BusinessPassWritten = false,
                ErrorCode = "LOCAL_AVAILABILITY_PROBE_FAILED"
            };
            await store.AppendAsync(snapshot, cancellationToken).ConfigureAwait(false);
            return snapshot;
        }
    }
}

public sealed class LocalAvailabilityMonitorWorker(
    LocalAvailabilityMonitorService monitor,
    BlackboxOptions options,
    ILocalAvailabilitySnapshotStore store,
    ILogger<LocalAvailabilityMonitorWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.LocalAvailabilityMonitorEnabled)
        {
            // Disabled means no probe and no persistence side effect.
            await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken).ConfigureAwait(false);
            return;
        }

        await store.InitializeAsync(stoppingToken).ConfigureAwait(false);
        var interval = TimeSpan.FromSeconds(Math.Clamp(
            options.LocalAvailabilityMonitorIntervalSeconds,
            60,
            24 * 60 * 60));
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await monitor.ProbeAsync(stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogWarning(
                    OperationalEventIds.AvailabilityProbeFailed,
                    "Local availability monitor iteration failed. exception_type={ExceptionType} target_accessed={TargetAccessed} run_created={RunCreated}",
                    BlackboxRedactor.FixedExceptionType(ex.GetType().Name), false, false);
            }

            await Task.Delay(interval, stoppingToken).ConfigureAwait(false);
        }
    }
}
