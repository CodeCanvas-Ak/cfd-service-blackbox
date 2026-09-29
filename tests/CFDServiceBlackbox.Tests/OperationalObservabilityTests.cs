using CFDServiceBlackbox.Configuration;
using CFDServiceBlackbox.Execution;
using CFDServiceBlackbox.Models;
using CFDServiceBlackbox.Observability;
using CFDServiceBlackbox.Scheduling;
using CFDServiceBlackbox.Storage;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CFDServiceBlackbox.Tests;

public sealed class OperationalObservabilityTests
{
    [Fact]
    public async Task Request_logs_use_stable_event_ids_correlation_and_redacted_path_only()
    {
        var logger = new CapturingLogger<OperationalLoggingMiddleware>();
        var metrics = new OperationalMetrics();
        var options = new BlackboxOptions { TestDeviceId = "DEVICE-SECRET" };
        var middleware = new OperationalLoggingMiddleware(
            context =>
            {
                context.Response.StatusCode = StatusCodes.Status204NoContent;
                return Task.CompletedTask;
            },
            logger,
            options,
            metrics);
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Get;
        context.Request.Path = "/device/DEVICE-SECRET";
        context.Request.QueryString = new QueryString("?token=must-not-log");
        context.Request.Headers[OperationalLoggingMiddleware.CorrelationHeader] = "corr-123";

        await middleware.InvokeAsync(context);

        Assert.Equal("corr-123", context.Response.Headers[OperationalLoggingMiddleware.CorrelationHeader]);
        Assert.Equal(
            [OperationalEventIds.RequestStarted.Id, OperationalEventIds.RequestCompleted.Id],
            logger.Entries.Select(entry => entry.EventId.Id));
        var combined = string.Join("\n", logger.Entries.Select(entry => entry.Message));
        Assert.Contains("<TEST_DEVICE_ID>", combined, StringComparison.Ordinal);
        Assert.DoesNotContain("DEVICE-SECRET", combined, StringComparison.Ordinal);
        Assert.DoesNotContain("must-not-log", combined, StringComparison.Ordinal);
        Assert.DoesNotContain("token", combined, StringComparison.OrdinalIgnoreCase);
        var completed = Assert.Single(logger.Entries, entry => entry.EventId == OperationalEventIds.RequestCompleted);
        Assert.True(Convert.ToInt64(completed.Fields["DurationMs"]) >= 0);
        Assert.Equal(0L, Convert.ToInt64(completed.Fields["RequestErrorCount"]));
        Assert.Equal(1, metrics.Snapshot().RequestCount);
    }

    [Fact]
    public async Task Request_errors_increment_structured_error_counter()
    {
        var logger = new CapturingLogger<OperationalLoggingMiddleware>();
        var metrics = new OperationalMetrics();
        var middleware = new OperationalLoggingMiddleware(
            context =>
            {
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                return Task.CompletedTask;
            },
            logger,
            new BlackboxOptions(),
            metrics);
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Get;
        context.Request.Path = "/api/status";

        await middleware.InvokeAsync(context);

        var completed = Assert.Single(logger.Entries, entry => entry.EventId == OperationalEventIds.RequestCompleted);
        Assert.Equal(1L, Convert.ToInt64(completed.Fields["RequestErrorCount"]));
        Assert.Contains("duration_ms=", completed.Message, StringComparison.Ordinal);
        Assert.Equal(1, metrics.Snapshot().ErrorCount);
    }

    [Theory]
    [InlineData("contains space")]
    [InlineData("contains/slash")]
    [InlineData("")]
    public void Invalid_correlation_values_are_replaced(string value)
    {
        var normalized = OperationalLoggingMiddleware.NormalizeCorrelationId(value);

        Assert.Equal(32, normalized.Length);
        Assert.True(normalized.All(char.IsAsciiHexDigit));
    }

    [Fact]
    public async Task Metrics_cover_disk_evidence_active_run_schedule_and_disabled_notifications()
    {
        var runs = new StubRunManager
        {
            ActiveRunIdValue = "active-run",
            History = new BlackboxHistoryResult([], [
                new BlackboxHistoryWarning("RUN_EVIDENCE_INCOMPLETE", "run-1", "INVALID", "isolated")
            ])
        };
        var schedules = new StubScheduleService([
            new BlackboxScheduleSnapshot { SuspendedReason = "SCHEDULE_RUN_FAILED" }
        ]);
        var metrics = new OperationalMetrics();
        metrics.RecordRequest(StatusCodes.Status500InternalServerError);
        metrics.RecordRunStarted();
        metrics.RecordRunCompleted(BlackboxRunState.ERROR);
        metrics.RecordStepCompleted(BlackboxRunState.ERROR);
        metrics.RecordOperationalError();
        var health = new OperationalHealthService(
            runs,
            schedules,
            new StubEvidenceStore("C:\\runtime"),
            new StubDiskProbe(new RuntimeDiskSnapshot(true, true, 2L * 1024 * 1024 * 1024, null)),
            NullLogger<OperationalHealthService>.Instance,
            metrics);

        var snapshot = await health.ReadAsync();

        Assert.True(snapshot.Ready);
        Assert.Equal("DEGRADED", snapshot.ServiceState);
        Assert.Equal("ready", snapshot.Status);
        Assert.True(snapshot.ActiveRun);
        Assert.Equal("active-run", snapshot.ActiveRunId);
        Assert.Equal(1, snapshot.EvidenceWarningCount);
        Assert.Equal(["RUN_EVIDENCE_INCOMPLETE"], snapshot.EvidenceWarningCodes);
        Assert.True(snapshot.ScheduleSuspended);
        Assert.Equal("SCHEDULE_RUN_FAILED", snapshot.ScheduleSuspendedReason);
        Assert.False(snapshot.NotificationsEnabled);
        Assert.Equal("APPROVED_ENTERPRISE_CHANNEL_NOT_CONFIGURED", snapshot.NotificationsBlockedReason);
        Assert.Equal(
            [
                "RUN_NON_PASSED",
                "RUN_UNKNOWN_TERMINAL",
                "EVIDENCE_DAMAGED",
                "AUTHORIZATION_EXPIRING",
                "SCHEDULE_SUSPENDED",
                "RUNTIME_DISK_LOW"
            ],
            snapshot.NotificationEventTypes);
        Assert.Equal(0, snapshot.NotificationFailureCount);
        Assert.Equal(0, snapshot.TargetRetryCount);
        Assert.Equal(1, snapshot.RequestErrorCount);
        Assert.Equal(1, snapshot.RunErrorCount);
        Assert.Equal(1, snapshot.StepErrorCount);
        Assert.Equal(1, snapshot.OperationalErrorCount);
        Assert.Equal(4, snapshot.ErrorCount);
        Assert.True(snapshot.RuntimeRootWritable);
        Assert.False(snapshot.FormalTargetVerified);
        Assert.Equal(
            "REQUIRES_APPROVED_FIELD_ACCEPTANCE_AND_INDEPENDENT_REVIT_ORACLE",
            snapshot.FormalTargetVerificationReason);
    }

    [Fact]
    public async Task Low_runtime_disk_is_not_ready_without_starting_or_retrying_a_run()
    {
        var runs = new StubRunManager { History = new BlackboxHistoryResult([], []) };
        var health = new OperationalHealthService(
            runs,
            new StubScheduleService([]),
            new StubEvidenceStore("C:\\runtime"),
            new StubDiskProbe(new RuntimeDiskSnapshot(true, true, OperationalHealthService.LowDiskThresholdBytes - 1, null)),
            NullLogger<OperationalHealthService>.Instance);

        var snapshot = await health.ReadAsync();

        Assert.False(snapshot.Ready);
        Assert.Equal("NOT_READY", snapshot.ServiceState);
        Assert.Equal("not_ready", snapshot.Status);
        Assert.True(snapshot.RuntimeDiskLow);
        Assert.Equal("RUNTIME_DISK_LOW", snapshot.RuntimeWarningCode);
        Assert.Equal(0, runs.StartCalls);
    }

    [Fact]
    public async Task Non_writable_runtime_is_distinct_from_liveness_and_not_ready()
    {
        var runs = new StubRunManager { History = new BlackboxHistoryResult([], []) };
        var health = new OperationalHealthService(
            runs,
            new StubScheduleService([]),
            new StubEvidenceStore("C:\\runtime"),
            new StubDiskProbe(new RuntimeDiskSnapshot(
                Accessible: true,
                Writable: false,
                FreeBytes: 2L * 1024 * 1024 * 1024,
                WarningCode: "RUNTIME_ROOT_NOT_WRITABLE")),
            NullLogger<OperationalHealthService>.Instance);

        var snapshot = await health.ReadAsync();

        Assert.False(snapshot.Ready);
        Assert.True(snapshot.RuntimeRootAccessible);
        Assert.False(snapshot.RuntimeRootWritable);
        Assert.Equal("RUNTIME_ROOT_NOT_WRITABLE", snapshot.RuntimeWarningCode);
        Assert.Equal(0, runs.StartCalls);
    }

    [Fact]
    public void Runtime_write_probe_reports_writable_and_leaves_no_probe_artifact()
    {
        var root = Path.Combine(Path.GetTempPath(), "cfd-runtime-write-probe-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var snapshot = new RuntimeDiskProbe().Read(root);

            Assert.True(snapshot.Accessible);
            Assert.True(snapshot.Writable);
            Assert.True(snapshot.FreeBytes > 0);
            Assert.Empty(Directory.EnumerateFiles(root, ".write-probe.*.tmp"));
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
            catch { }
        }
    }

    [Fact]
    public async Task Run_and_step_logs_include_stable_run_scenario_case_and_duration_fields_without_target_access()
    {
        var root = Path.Combine(Path.GetTempPath(), "cfd-observability-tests", Guid.NewGuid().ToString("N"));
        var transport = new FakeBlackboxTransport(_ =>
            throw new InvalidOperationException("Blocked observability test must not access target."));
        try
        {
            var options = new BlackboxOptions();
            options.Normalize();
            var store = new BlackboxEvidenceStore(root);
            var metrics = new OperationalMetrics();
            var stepLogger = new CapturingLogger<BlackboxScenarioExecutor>();
            var runLogger = new CapturingLogger<BlackboxRunManager>();
            var executor = new BlackboxScenarioExecutor(options, store, transport, stepLogger, metrics);
            await using var manager = new BlackboxRunManager(store, executor, options, runLogger, metrics);

            var started = await manager.StartAsync(BlackboxScenarioIds.Foundation);
            var terminal = await TestWait.UntilTerminalAsync(manager, started.Run!.RunId);

            Assert.Equal(BlackboxRunState.BLOCKED, terminal.State);
            Assert.Empty(transport.Requests);
            var runStarted = Assert.Single(runLogger.Entries, entry => entry.EventId == OperationalEventIds.RunStarted);
            var runCompleted = Assert.Single(runLogger.Entries, entry => entry.EventId == OperationalEventIds.RunCompleted);
            Assert.Equal(terminal.RunId, runStarted.Fields["run_id"]);
            Assert.Equal(terminal.ScenarioId, runStarted.Fields["scenario_id"]);
            Assert.Equal(terminal.RunId, runCompleted.Fields["run_id"]);
            Assert.True(Convert.ToInt64(runCompleted.Fields["duration_ms"]) >= 0);

            Assert.NotEmpty(stepLogger.Entries);
            Assert.All(stepLogger.Entries, entry =>
            {
                Assert.Equal(OperationalEventIds.StepCompleted, entry.EventId);
                Assert.Equal(terminal.RunId, entry.Fields["run_id"]);
                Assert.Equal(terminal.ScenarioId, entry.Fields["scenario_id"]);
                Assert.False(string.IsNullOrWhiteSpace(entry.Fields["case_id"]?.ToString()));
                Assert.True(Convert.ToInt64(entry.Fields["duration_ms"]) >= 0);
            });
            var counters = metrics.Snapshot();
            Assert.Equal(1, counters.RunStartedCount);
            Assert.Equal(1, counters.RunCompletedCount);
            Assert.Equal(1, counters.RunNonPassedCount);
            Assert.Equal(terminal.Steps.Count, counters.StepCompletedCount);
        }
        finally
        {
            try
            {
                if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            }
            catch { }
        }
    }

    private sealed class StubDiskProbe(RuntimeDiskSnapshot snapshot) : IRuntimeDiskProbe
    {
        public RuntimeDiskSnapshot Read(string runtimeRoot) => snapshot;
    }

    private sealed class StubRunManager : IBlackboxRunManager
    {
        public IReadOnlyCollection<BlackboxScenarioDefinition> Scenarios => [];
        public string? ActiveRunId => ActiveRunIdValue;
        public string? ActiveRunIdValue { get; init; }
        public BlackboxHistoryResult History { get; init; } = new([], []);
        public int StartCalls { get; private set; }
        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<BlackboxStartRunResult> StartAsync(string? scenarioId, CancellationToken cancellationToken = default)
        {
            StartCalls++;
            throw new InvalidOperationException("Health reads must not start runs.");
        }
        public Task<BlackboxStartRunResult> StartAsync(string? scenarioId, BlackboxRunStartContext startContext, CancellationToken cancellationToken = default) =>
            StartAsync(scenarioId, cancellationToken);
        public Task<BlackboxRunResult?> GetAsync(string runId, CancellationToken cancellationToken = default) => Task.FromResult<BlackboxRunResult?>(null);
        public Task<BlackboxHistoryResult> ListAsync(CancellationToken cancellationToken = default) => Task.FromResult(History);
        public Task<BlackboxCancelResult> CancelAsync(string runId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new BlackboxCancelResult(false, false, null));
    }

    private sealed class StubScheduleService(IReadOnlyList<BlackboxScheduleSnapshot> snapshots) : IBlackboxScheduleService
    {
        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task TickAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<BlackboxScheduleSnapshot>> ListAsync(CancellationToken cancellationToken = default) => Task.FromResult(snapshots);
        public Task<BlackboxScheduleUpdateResult> UpdateAsync(string scheduleId, BlackboxScheduleUpdateRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new BlackboxScheduleUpdateResult(false, null));
    }

    private sealed class StubEvidenceStore(string rootDirectory) : IBlackboxEvidenceStore
    {
        public string RootDirectory => rootDirectory;
        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task CreateRunAsync(BlackboxRunResult result, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task WriteResultAsync(BlackboxRunResult result, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task AppendEventAsync(string runId, BlackboxRunEvent runEvent, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<BlackboxFinalCommitResult> CommitFinalAsync(BlackboxRunResult result, BlackboxRunEvent completionEvent, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<BlackboxRunResult?> ReadRunAsync(string runId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<BlackboxHistoryResult> ListRunsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<BlackboxHistoryResult> ListRunsAsync(BlackboxHistoryQuery query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public string GetPublicPath(string runId, string fileName) => throw new NotSupportedException();
    }

    private sealed record LogEntry(
        EventId EventId,
        string Message,
        IReadOnlyDictionary<string, object?> Fields);

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<LogEntry> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var fields = state is IEnumerable<KeyValuePair<string, object?>> values
                ? values.Where(pair => pair.Key != "{OriginalFormat}").ToDictionary(pair => pair.Key, pair => pair.Value)
                : new Dictionary<string, object?>();
            Entries.Add(new LogEntry(eventId, formatter(state, exception), fields));
        }
    }
}
