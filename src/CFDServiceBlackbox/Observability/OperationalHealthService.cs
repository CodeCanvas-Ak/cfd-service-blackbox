using System.Text.Json.Serialization;
using CFDServiceBlackbox.Execution;
using CFDServiceBlackbox.Scheduling;
using CFDServiceBlackbox.Security;
using CFDServiceBlackbox.Storage;

namespace CFDServiceBlackbox.Observability;

public sealed record RuntimeDiskSnapshot(
    bool Accessible,
    bool Writable,
    long? FreeBytes,
    string? WarningCode);

public interface IRuntimeDiskProbe
{
    RuntimeDiskSnapshot Read(string runtimeRoot);
}

public sealed class RuntimeDiskProbe : IRuntimeDiskProbe
{
    public RuntimeDiskSnapshot Read(string runtimeRoot)
    {
        try
        {
            var fullPath = Path.GetFullPath(runtimeRoot);
            var root = Path.GetPathRoot(fullPath);
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(fullPath))
                return new RuntimeDiskSnapshot(false, false, null, "RUNTIME_ROOT_UNAVAILABLE");
            var drive = new DriveInfo(root);
            if (!drive.IsReady)
                return new RuntimeDiskSnapshot(false, false, null, "RUNTIME_DRIVE_NOT_READY");

            var probePath = Path.Combine(fullPath, $".write-probe.{Guid.NewGuid():N}.tmp");
            try
            {
                using var probe = new FileStream(
                    probePath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 1,
                    FileOptions.DeleteOnClose | FileOptions.WriteThrough);
                probe.WriteByte(0);
                probe.Flush(flushToDisk: true);
                return new RuntimeDiskSnapshot(true, true, drive.AvailableFreeSpace, null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new RuntimeDiskSnapshot(true, false, drive.AvailableFreeSpace, "RUNTIME_ROOT_NOT_WRITABLE");
            }
            finally
            {
                try { if (File.Exists(probePath)) File.Delete(probePath); }
                catch { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new RuntimeDiskSnapshot(false, false, null, "RUNTIME_DISK_STATUS_UNAVAILABLE");
        }
    }
}

public sealed class OperationalSnapshot
{
    // Stable probe-facing status used by the formal health contract. Keep the
    // richer service_state field below for local diagnostics and UI details.
    [JsonPropertyName("status")]
    public string Status => Ready ? "ready" : "not_ready";

    [JsonPropertyName("service_state")]
    public string ServiceState { get; init; } = "READY";

    [JsonPropertyName("ready")]
    public bool Ready { get; init; }

    [JsonPropertyName("runtime_root_accessible")]
    public bool RuntimeRootAccessible { get; init; }

    [JsonPropertyName("runtime_root_writable")]
    public bool RuntimeRootWritable { get; init; }

    [JsonPropertyName("runtime_free_bytes")]
    public long? RuntimeFreeBytes { get; init; }

    [JsonPropertyName("runtime_disk_low")]
    public bool RuntimeDiskLow { get; init; }

    [JsonPropertyName("runtime_warning_code")]
    public string? RuntimeWarningCode { get; init; }

    [JsonPropertyName("active_run")]
    public bool ActiveRun { get; init; }

    [JsonPropertyName("active_run_id")]
    public string? ActiveRunId { get; init; }

    [JsonPropertyName("evidence_warning_count")]
    public int EvidenceWarningCount { get; init; }

    [JsonPropertyName("evidence_warning_codes")]
    public IReadOnlyList<string> EvidenceWarningCodes { get; init; } = [];

    [JsonPropertyName("schedule_suspended")]
    public bool ScheduleSuspended { get; init; }

    [JsonPropertyName("schedule_suspended_reason")]
    public string? ScheduleSuspendedReason { get; init; }

    [JsonPropertyName("notifications_enabled")]
    public bool NotificationsEnabled => false;

    [JsonPropertyName("notifications_blocked_reason")]
    public string NotificationsBlockedReason => "APPROVED_ENTERPRISE_CHANNEL_NOT_CONFIGURED";

    [JsonPropertyName("notification_event_types")]
    public IReadOnlyList<string> NotificationEventTypes =>
    [
        "RUN_NON_PASSED",
        "RUN_UNKNOWN_TERMINAL",
        "EVIDENCE_DAMAGED",
        "AUTHORIZATION_EXPIRING",
        "SCHEDULE_SUSPENDED",
        "RUNTIME_DISK_LOW"
    ];

    [JsonPropertyName("notification_failure_count")]
    public long NotificationFailureCount => 0;

    [JsonPropertyName("target_retry_count")]
    public int TargetRetryCount => 0;

    [JsonPropertyName("request_count")]
    public long RequestCount { get; init; }

    [JsonPropertyName("request_error_count")]
    public long RequestErrorCount { get; init; }

    [JsonPropertyName("run_started_count")]
    public long RunStartedCount { get; init; }

    [JsonPropertyName("run_completed_count")]
    public long RunCompletedCount { get; init; }

    [JsonPropertyName("run_non_passed_count")]
    public long RunNonPassedCount { get; init; }

    [JsonPropertyName("run_error_count")]
    public long RunErrorCount { get; init; }

    [JsonPropertyName("step_completed_count")]
    public long StepCompletedCount { get; init; }

    [JsonPropertyName("step_error_count")]
    public long StepErrorCount { get; init; }

    [JsonPropertyName("operational_error_count")]
    public long OperationalErrorCount { get; init; }

    [JsonPropertyName("error_count")]
    public long ErrorCount { get; init; }

    [JsonPropertyName("availability_probe_count")]
    public long AvailabilityProbeCount { get; init; }

    [JsonPropertyName("availability_probe_failure_count")]
    public long AvailabilityProbeFailureCount { get; init; }

    [JsonPropertyName("formal_target_verified")]
    public bool FormalTargetVerified => false;

    [JsonPropertyName("formal_target_verification_reason")]
    public string FormalTargetVerificationReason =>
        "REQUIRES_APPROVED_FIELD_ACCEPTANCE_AND_INDEPENDENT_REVIT_ORACLE";
}

public sealed class OperationalHealthService(
    IBlackboxRunManager runs,
    IBlackboxScheduleService schedules,
    IBlackboxEvidenceStore evidence,
    IRuntimeDiskProbe disk,
    ILogger<OperationalHealthService> logger,
    OperationalMetrics? metrics = null)
{
    internal const long LowDiskThresholdBytes = 512L * 1024 * 1024;

    public async Task<OperationalSnapshot> ReadAsync(CancellationToken cancellationToken = default)
    {
        var diskSnapshot = disk.Read(evidence.RootDirectory);
        var evidenceWarnings = Array.Empty<string>();
        var evidenceSourceAvailable = true;
        try
        {
            var history = await runs.ListAsync(cancellationToken).ConfigureAwait(false);
            evidenceWarnings = history.Warnings
                .Select(warning => warning.Code)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToArray();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            metrics?.RecordOperationalError();
            evidenceSourceAvailable = false;
            evidenceWarnings = ["EVIDENCE_WARNING_SOURCE_UNAVAILABLE"];
            logger.LogWarning(
                OperationalEventIds.HealthSourceUnavailable,
                "Operational health source unavailable. source={Source} exception_type={ExceptionType}",
                "evidence",
                BlackboxRedactor.FixedExceptionType(ex.GetType().Name));
        }

        string? suspensionReason = null;
        var scheduleSourceAvailable = true;
        try
        {
            suspensionReason = (await schedules.ListAsync(cancellationToken).ConfigureAwait(false))
                .Select(schedule => schedule.SuspendedReason)
                .FirstOrDefault(reason => !string.IsNullOrWhiteSpace(reason));
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            metrics?.RecordOperationalError();
            scheduleSourceAvailable = false;
            suspensionReason = "SCHEDULE_STATUS_UNAVAILABLE";
            logger.LogWarning(
                OperationalEventIds.HealthSourceUnavailable,
                "Operational health source unavailable. source={Source} exception_type={ExceptionType}",
                "schedule",
                BlackboxRedactor.FixedExceptionType(ex.GetType().Name));
        }

        var diskLow = diskSnapshot.FreeBytes is { } free && free < LowDiskThresholdBytes;
        var ready = diskSnapshot.Accessible && diskSnapshot.Writable && !diskLow && evidenceSourceAvailable && scheduleSourceAvailable;
        var degraded = evidenceWarnings.Length > 0 || !string.IsNullOrWhiteSpace(suspensionReason);
        var activeRunId = runs.ActiveRunId;
        var counters = (metrics ?? new OperationalMetrics()).Snapshot();
        return new OperationalSnapshot
        {
            ServiceState = !ready ? "NOT_READY" : degraded ? "DEGRADED" : "READY",
            Ready = ready,
            RuntimeRootAccessible = diskSnapshot.Accessible,
            RuntimeRootWritable = diskSnapshot.Writable,
            RuntimeFreeBytes = diskSnapshot.FreeBytes,
            RuntimeDiskLow = diskLow,
            RuntimeWarningCode = diskSnapshot.WarningCode ?? (diskLow ? "RUNTIME_DISK_LOW" : null),
            ActiveRun = activeRunId is not null,
            ActiveRunId = activeRunId,
            EvidenceWarningCount = evidenceWarnings.Length,
            EvidenceWarningCodes = evidenceWarnings,
            ScheduleSuspended = !string.IsNullOrWhiteSpace(suspensionReason),
            ScheduleSuspendedReason = suspensionReason,
            RequestCount = counters.RequestCount,
            RequestErrorCount = counters.RequestErrorCount,
            RunStartedCount = counters.RunStartedCount,
            RunCompletedCount = counters.RunCompletedCount,
            RunNonPassedCount = counters.RunNonPassedCount,
            RunErrorCount = counters.RunErrorCount,
            StepCompletedCount = counters.StepCompletedCount,
            StepErrorCount = counters.StepErrorCount,
            OperationalErrorCount = counters.OperationalErrorCount,
            ErrorCount = counters.ErrorCount,
            AvailabilityProbeCount = counters.AvailabilityProbeCount,
            AvailabilityProbeFailureCount = counters.AvailabilityProbeFailureCount
        };
    }
}
