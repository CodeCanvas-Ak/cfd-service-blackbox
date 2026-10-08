using System.Collections.Concurrent;
using CFDServiceBlackbox.Configuration;
using CFDServiceBlackbox.Models;
using CFDServiceBlackbox.Observability;
using CFDServiceBlackbox.Security;
using CFDServiceBlackbox.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace CFDServiceBlackbox.Execution;

public interface IBlackboxRunManager
{
    IReadOnlyCollection<BlackboxScenarioDefinition> Scenarios { get; }
    string? ActiveRunId { get; }
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task<BlackboxStartRunResult> StartAsync(string? scenarioId, CancellationToken cancellationToken = default);
    Task<BlackboxStartRunResult> StartAsync(
        string? scenarioId,
        BlackboxRunStartContext startContext,
        CancellationToken cancellationToken = default);
    Task<BlackboxRunResult?> GetAsync(string runId, CancellationToken cancellationToken = default);
    Task<BlackboxHistoryResult> ListAsync(CancellationToken cancellationToken = default);
    Task<BlackboxHistoryResult> ListAsync(
        BlackboxHistoryQuery query,
        CancellationToken cancellationToken = default) => ListAsync(cancellationToken);
    Task<BlackboxCancelResult> CancelAsync(string runId, CancellationToken cancellationToken = default);
}

public sealed class BlackboxRunManager : IBlackboxRunManager, IAsyncDisposable
{
    private readonly IBlackboxEvidenceStore _evidence;
    private readonly BlackboxScenarioExecutor _executor;
    private readonly BlackboxOptions _options;
    private readonly ILogger<BlackboxRunManager> _logger;
    private readonly OperationalMetrics _metrics;
    private readonly IAuthenticatedMonitorStatusReader? _authenticatedMonitor;
    private readonly IAuthenticatedBrowserSessionValidator? _authenticatedSessionValidator;
    private readonly IReadOnlyDictionary<string, BlackboxScenarioDefinition> _scenarios;
    private readonly ConcurrentDictionary<string, RunHandle> _runs = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _startGate = new(1, 1);
    private readonly SemaphoreSlim _initializeGate = new(1, 1);
    private string? _activeRunId;
    private int _initialized;

    public BlackboxRunManager(
        IBlackboxEvidenceStore evidence,
        BlackboxScenarioExecutor executor,
        BlackboxOptions? options = null,
        ILogger<BlackboxRunManager>? logger = null,
        OperationalMetrics? metrics = null,
        IAuthenticatedMonitorStatusReader? authenticatedMonitor = null,
        IAuthenticatedBrowserSessionValidator? authenticatedSessionValidator = null)
    {
        _evidence = evidence;
        _executor = executor;
        _options = options ?? new BlackboxOptions();
        _logger = logger ?? NullLogger<BlackboxRunManager>.Instance;
        _metrics = metrics ?? new OperationalMetrics();
        _authenticatedMonitor = authenticatedMonitor;
        _authenticatedSessionValidator = authenticatedSessionValidator;
        _scenarios = BlackboxCaseCatalog.Scenarios.ToDictionary(item => item.Id, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyCollection<BlackboxScenarioDefinition> Scenarios => _scenarios.Values.ToArray();
    public string? ActiveRunId => Volatile.Read(ref _activeRunId);
    internal int TrackedRunCount => _runs.Count;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _initialized) != 0)
            return;

        await _initializeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Volatile.Read(ref _initialized) != 0)
                return;

            // Mark the manager initialized only after the store has completed
            // successfully. A failed startup must remain retryable.
            await _evidence.InitializeAsync(cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref _initialized, 1);
        }
        finally
        {
            _initializeGate.Release();
        }
    }

    public Task<BlackboxStartRunResult> StartAsync(string? scenarioId, CancellationToken cancellationToken = default) =>
        StartAsync(scenarioId, BlackboxRunStartContext.Manual, cancellationToken);

    public async Task<BlackboxStartRunResult> StartAsync(
        string? scenarioId,
        BlackboxRunStartContext startContext,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(scenarioId) ||
            !_scenarios.ContainsKey(scenarioId.Trim()))
            return new BlackboxStartRunResult(false, null, "SCENARIO_NOT_FOUND", "未知黑盒测试场景。");

        var scenario = _scenarios[scenarioId.Trim()];
        await _startGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await InitializeAsync(cancellationToken).ConfigureAwait(false);
            var active = ActiveRunId;
            if (active is not null)
                return new BlackboxStartRunResult(
                    false,
                    await GetAsync(active, cancellationToken).ConfigureAwait(false),
                    "RUN_ALREADY_ACTIVE",
                    "已有黑盒测试正在运行；同一进程同时只允许一个运行。");

            if (scenario.RequiresAuthenticatedBrowserSession && !await EnsureAuthenticatedSessionAsync(cancellationToken).ConfigureAwait(false))
                return new BlackboxStartRunResult(
                    false,
                    null,
                    "AUTHENTICATED_BROWSER_SESSION_REQUIRED",
                    "该场景需要先通过认证浏览器 SSO/Django Session 门禁；认证监测未确认当前可用 Session，未创建运行。");

            var now = DateTimeOffset.UtcNow;
            var run = new BlackboxRunResult
            {
                RunId = Guid.NewGuid().ToString("D"),
                ScenarioId = scenarioId.Trim(),
                CaseIds = scenario.CaseIds.ToArray(),
                State = BlackboxRunState.PENDING,
                StartedAtUtc = now,
                Message = "等待黑盒执行器启动",
                Provenance = BlackboxRunProvenanceFactory.Create(_options, scenarioId.Trim(), startContext)
            };
            var handle = new RunHandle(run);
            if (!_runs.TryAdd(run.RunId, handle))
                return new BlackboxStartRunResult(false, null, "RUN_CREATE_FAILED", "无法创建黑盒运行记录。");
            Interlocked.CompareExchange(ref _activeRunId, run.RunId, null);
            try
            {
                await _evidence.CreateRunAsync(run, cancellationToken).ConfigureAwait(false);
                _metrics.RecordRunStarted();
                _logger.LogInformation(
                    OperationalEventIds.RunStarted,
                    "Blackbox run started. run_id={run_id} scenario_id={scenario_id} run_origin={run_origin}",
                    run.RunId,
                    run.ScenarioId,
                    run.Provenance?.RunOrigin ?? startContext.RunOrigin);
                handle.Task = Task.Run(() => ExecuteLifecycleAsync(handle), CancellationToken.None);
                return new BlackboxStartRunResult(true, Snapshot(run));
            }
            catch
            {
                _runs.TryRemove(run.RunId, out _);
                Interlocked.CompareExchange(ref _activeRunId, null, run.RunId);
                throw;
            }
        }
        finally
        {
            _startGate.Release();
        }
    }

    private async Task<bool> EnsureAuthenticatedSessionAsync(CancellationToken cancellationToken)
    {
        if (_authenticatedMonitor is null)
            return false;

        var current = await _authenticatedMonitor.ReadAsync(cancellationToken).ConfigureAwait(false);
        if (current.IsAuthenticatedSessionUsable)
            return true;

        return _authenticatedSessionValidator is not null &&
            await _authenticatedSessionValidator.ValidateAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<BlackboxRunResult?> GetAsync(string runId, CancellationToken cancellationToken = default)
    {
        if (!IsSafeRunId(runId)) return null;
        if (_runs.TryGetValue(runId, out var handle))
            return Volatile.Read(ref handle.FinalEvidenceCommitted) != 0
                ? await _evidence.ReadRunAsync(runId, cancellationToken).ConfigureAwait(false)
                : Snapshot(handle.Run);
        return await _evidence.ReadRunAsync(runId, cancellationToken).ConfigureAwait(false);
    }

    public Task<BlackboxHistoryResult> ListAsync(CancellationToken cancellationToken = default) =>
        _evidence.ListRunsAsync(cancellationToken);

    public Task<BlackboxHistoryResult> ListAsync(
        BlackboxHistoryQuery query,
        CancellationToken cancellationToken = default) =>
        _evidence.ListRunsAsync(query, cancellationToken);

    public async Task<BlackboxCancelResult> CancelAsync(string runId, CancellationToken cancellationToken = default)
    {
        if (!IsSafeRunId(runId)) return new BlackboxCancelResult(false, false, null);
        if (!_runs.TryGetValue(runId, out var handle))
        {
            var stored = await _evidence.ReadRunAsync(runId, cancellationToken).ConfigureAwait(false);
            return new BlackboxCancelResult(stored is not null, false, stored);
        }

        if (handle.Run.State.IsTerminal() || Volatile.Read(ref handle.Finalizing) != 0)
            return new BlackboxCancelResult(true, false, Snapshot(handle.Run));
        try
        {
            handle.Cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            var terminal = await _evidence.ReadRunAsync(runId, cancellationToken).ConfigureAwait(false);
            return new BlackboxCancelResult(terminal is not null, false, terminal);
        }
        try
        {
            await _evidence.AppendEventAsync(
                runId,
                new BlackboxRunEvent(DateTimeOffset.UtcNow, "run.cancel_requested", State: BlackboxRunState.CANCELLED, Code: "CANCEL_REQUESTED", Message: "收到取消请求。"),
                cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // The lifecycle still observes the cancellation and will attempt
            // its final evidence commit; do not expose an exception body.
        }
        return new BlackboxCancelResult(true, true, Snapshot(handle.Run));
    }

    private async Task ExecuteLifecycleAsync(RunHandle handle)
    {
        var run = handle.Run;
        BlackboxExecutionOutcome outcome;
        try
        {
            run.State = BlackboxRunState.RUNNING;
            run.Message = "黑盒执行器运行中";
            await _evidence.AppendEventAsync(
                run.RunId,
                new BlackboxRunEvent(DateTimeOffset.UtcNow, "run.started", State: BlackboxRunState.RUNNING),
                handle.Cancellation.Token).ConfigureAwait(false);
            await _evidence.WriteResultAsync(run, handle.Cancellation.Token).ConfigureAwait(false);

            outcome = await _executor.ExecuteAsync(run, handle.Cancellation.Token).ConfigureAwait(false);
            if (handle.Cancellation.IsCancellationRequested)
                outcome = new BlackboxExecutionOutcome(BlackboxRunState.CANCELLED, "CANCELLED", "运行已取消。");
        }
        catch (OperationCanceledException)
        {
            outcome = new BlackboxExecutionOutcome(BlackboxRunState.CANCELLED, "CANCELLED", "运行已取消。");
        }
        catch (Exception ex)
        {
            _logger.LogError(
                OperationalEventIds.RunFailed,
                "Blackbox run lifecycle failed. run_id={run_id} scenario_id={scenario_id} exception_type={exception_type}",
                run.RunId,
                run.ScenarioId,
                BlackboxRedactor.FixedExceptionType(ex.GetType().Name));
            outcome = new BlackboxExecutionOutcome(
                BlackboxRunState.ERROR,
                "BLACKBOX_RUNNER_EXCEPTION",
                "黑盒执行器自身发生异常。",
                "BLACKBOX_RUNNER_EXCEPTION",
                ex.GetType().Name);
            try
            {
                await _evidence.AppendEventAsync(
                    run.RunId,
                    new BlackboxRunEvent(
                        DateTimeOffset.UtcNow,
                        "run.error",
                        State: BlackboxRunState.ERROR,
                        Code: "BLACKBOX_RUNNER_EXCEPTION",
                        Message: "黑盒执行器自身发生异常。"),
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch { }
        }

        var candidate = Snapshot(run);
        candidate.State = outcome.State;
        candidate.ObservedCode = outcome.ObservedCode;
        candidate.Message = outcome.Message;
        candidate.ErrorCode = outcome.ErrorCode;
        candidate.ErrorMessage = outcome.ErrorMessage;
        candidate.EndedAtUtc = DateTimeOffset.UtcNow;
        candidate.DurationMs = Math.Max(0, (long)(candidate.EndedAtUtc.Value - candidate.StartedAtUtc).TotalMilliseconds);
        Volatile.Write(ref handle.Finalizing, 1);

        var commit = await _evidence.CommitFinalAsync(
            candidate,
            new BlackboxRunEvent(
                candidate.EndedAtUtc.Value,
                "run.completed",
                State: candidate.State,
                Code: candidate.ObservedCode,
                Message: candidate.Message),
            CancellationToken.None).ConfigureAwait(false);
        if (commit.Committed)
        {
            _runs.TryRemove(new KeyValuePair<string, RunHandle>(run.RunId, handle));
            PublishTerminal(run, candidate);
            _metrics.RecordRunCompleted(candidate.State);
            _logger.LogInformation(
                OperationalEventIds.RunCompleted,
                "Blackbox run completed. run_id={run_id} scenario_id={scenario_id} state={state} duration_ms={duration_ms} observed_code={observed_code} target_accessed={target_accessed}",
                candidate.RunId,
                candidate.ScenarioId,
                candidate.State,
                candidate.DurationMs ?? 0,
                candidate.ObservedCode,
                candidate.TargetAccessed);
            Volatile.Write(ref handle.FinalEvidenceCommitted, 1);
            Interlocked.CompareExchange(ref _activeRunId, null, run.RunId);
            handle.Cancellation.Dispose();
        }
        else
        {
            _metrics.RecordOperationalError();
            _logger.LogError(
                OperationalEventIds.RunFailed,
                "Blackbox run final evidence commit failed. run_id={run_id} scenario_id={scenario_id} failure_code={failure_code}",
                run.RunId,
                run.ScenarioId,
                BlackboxRedactor.RedactInline(commit.FailureReason ?? "UNKNOWN_FAILURE"));
            run.State = BlackboxRunState.RUNNING;
            run.ObservedCode = "FINAL_EVIDENCE_PERSIST_FAILED";
            run.ErrorCode = "FINAL_EVIDENCE_PERSIST_FAILED";
            run.ErrorMessage = commit.FailureReason;
            run.Message = "最终黑盒证据提交失败；本轮不能判定为通过。";
            run.EndedAtUtc = null;
            run.DurationMs = null;
            await SafeWriteFailureAsync(run).ConfigureAwait(false);
        }
    }

    private static void PublishTerminal(BlackboxRunResult target, BlackboxRunResult source)
    {
        target.State = source.State;
        target.ObservedCode = source.ObservedCode;
        target.Message = source.Message;
        target.ErrorCode = source.ErrorCode;
        target.ErrorMessage = source.ErrorMessage;
        target.EndedAtUtc = source.EndedAtUtc;
        target.DurationMs = source.DurationMs;
        target.FinalCommitId = source.FinalCommitId;
        target.TargetAccessed = source.TargetAccessed;
    }

    private async Task SafeWriteFailureAsync(BlackboxRunResult run)
    {
        try { await _evidence.WriteResultAsync(run, CancellationToken.None).ConfigureAwait(false); }
        catch { }
    }

    private static BlackboxRunResult Snapshot(BlackboxRunResult source)
    {
        var snapshot = new BlackboxRunResult
        {
            SchemaVersion = source.SchemaVersion,
            RunId = source.RunId,
            ScenarioId = source.ScenarioId,
            CaseIds = source.CaseIds?.ToArray(),
            State = source.State,
            StartedAtUtc = source.StartedAtUtc,
            EndedAtUtc = source.EndedAtUtc,
            DurationMs = source.DurationMs,
            TargetAccessed = source.TargetAccessed,
            Evidence = new BlackboxEvidenceSummary
            {
                RunDirectory = source.Evidence.RunDirectory,
                ResultPath = source.Evidence.ResultPath,
                EventsPath = source.Evidence.EventsPath,
                FinalCommitPath = source.Evidence.FinalCommitPath
            },
            Provenance = source.Provenance is null ? null : new BlackboxRunProvenance
            {
                RunOrigin = source.Provenance.RunOrigin,
                ScenarioContractId = source.Provenance.ScenarioContractId,
                ContractId = source.Provenance.ContractId,
                RequirementIds = source.Provenance.RequirementIds.ToArray(),
                ExecutorSourceCommit = source.Provenance.ExecutorSourceCommit,
                ReleaseCommit = source.Provenance.ReleaseCommit,
                RunnerVersion = source.Provenance.RunnerVersion,
                TargetAlias = source.Provenance.TargetAlias,
                TargetEndpointFingerprint = source.Provenance.TargetEndpointFingerprint,
                DeviceFingerprint = source.Provenance.DeviceFingerprint,
                ExpectedRevitVersion = source.Provenance.ExpectedRevitVersion,
                ExpectedExecutorVersion = source.Provenance.ExpectedExecutorVersion,
                ScheduleId = source.Provenance.ScheduleId,
                MonitorProfileId = source.Provenance.MonitorProfileId,
                MonitorRequestId = source.Provenance.MonitorRequestId,
                AuthorizationReferenceFingerprint = source.Provenance.AuthorizationReferenceFingerprint,
                AuthorizedFromUtc = source.Provenance.AuthorizedFromUtc,
                AuthorizedUntilUtc = source.Provenance.AuthorizedUntilUtc
            },
            EvidenceIntegrity = source.EvidenceIntegrity,
            ObservedCode = source.ObservedCode,
            Message = source.Message,
            ErrorCode = source.ErrorCode,
            ErrorMessage = source.ErrorMessage,
            FinalCommitId = source.FinalCommitId,
            Steps = source.Steps.Select(step => new BlackboxStepResult
            {
                StepId = step.StepId,
                CaseId = step.CaseId,
                State = step.State,
                StartedAtUtc = step.StartedAtUtc,
                EndedAtUtc = step.EndedAtUtc,
                DurationMs = step.DurationMs,
                Method = step.Method,
                Path = step.Path,
                HttpStatus = step.HttpStatus,
                ContentType = step.ContentType,
                ResponseBytes = step.ResponseBytes,
                ObservedCode = step.ObservedCode,
                Message = step.Message,
                Assertions = step.Assertions.Select(assertion => new BlackboxAssertionSummary { Name = assertion.Name, Passed = assertion.Passed }).ToList(),
                Evidence = step.Evidence.ToList()
            }).ToList()
        };
        return snapshot;
    }

    private static bool IsSafeRunId(string? runId) =>
        !string.IsNullOrWhiteSpace(runId) &&
        runId.Length <= 100 &&
        !runId.Contains("..", StringComparison.Ordinal) &&
        !runId.Contains('/') &&
        !runId.Contains('\\');

    public async ValueTask DisposeAsync()
    {
        var activeTasks = _runs.Values
            .Select(async handle =>
            {
                try { handle.Cancellation.Cancel(); }
                catch (ObjectDisposedException) { }

                if (handle.Task is { } task)
                {
                    try { await task.ConfigureAwait(false); }
                    catch { /* lifecycle records its own failure where possible */ }
                }

                handle.Cancellation.Dispose();
            })
            .ToArray();
        await Task.WhenAll(activeTasks).ConfigureAwait(false);

        _initializeGate.Dispose();
        _startGate.Dispose();
    }

    private sealed class RunHandle
    {
        public RunHandle(BlackboxRunResult run) => Run = run;
        public BlackboxRunResult Run { get; }
        public CancellationTokenSource Cancellation { get; } = new();
        public Task? Task { get; set; }
        public int FinalEvidenceCommitted;
        public int Finalizing;
    }
}
