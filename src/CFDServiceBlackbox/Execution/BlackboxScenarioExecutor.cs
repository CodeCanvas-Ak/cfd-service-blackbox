using CFDServiceBlackbox.Configuration;
using CFDServiceBlackbox.Models;
using CFDServiceBlackbox.Observability;
using CFDServiceBlackbox.Security;
using CFDServiceBlackbox.Storage;
using CFDServiceBlackbox.Transport;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;

namespace CFDServiceBlackbox.Execution;

public sealed class BlackboxScenarioExecutor
{
    private const int CommandConcurrencyCasesCount = 4;
    private readonly BlackboxOptions _options;
    private readonly IBlackboxEvidenceStore _evidence;
    private readonly IBlackboxTransport _transport;
    private readonly ILogger<BlackboxScenarioExecutor> _logger;
    private readonly OperationalMetrics _metrics;
    private readonly bool _allowAuthenticatedBrowserFixture;
    private readonly IAuthenticatedMonitorStatusReader? _authenticatedMonitor;
    private readonly IAiApiKeyStore? _aiApiKeyStore;

    public BlackboxScenarioExecutor(
        BlackboxOptions options,
        IBlackboxEvidenceStore evidence,
        IBlackboxTransport transport,
        ILogger<BlackboxScenarioExecutor>? logger = null,
        OperationalMetrics? metrics = null,
        IAuthenticatedMonitorStatusReader? authenticatedMonitor = null,
        IAiApiKeyStore? aiApiKeyStore = null)
        : this(options, evidence, transport, logger, metrics, allowAuthenticatedBrowserFixture: false, authenticatedMonitor: authenticatedMonitor, aiApiKeyStore: aiApiKeyStore)
    {
    }

    private BlackboxScenarioExecutor(
        BlackboxOptions options,
        IBlackboxEvidenceStore evidence,
        IBlackboxTransport transport,
        ILogger<BlackboxScenarioExecutor>? logger,
        OperationalMetrics? metrics,
        bool allowAuthenticatedBrowserFixture,
        IAuthenticatedMonitorStatusReader? authenticatedMonitor = null,
        IAiApiKeyStore? aiApiKeyStore = null)
    {
        _options = options;
        _evidence = evidence;
        _transport = transport;
        _logger = logger ?? NullLogger<BlackboxScenarioExecutor>.Instance;
        _metrics = metrics ?? new OperationalMetrics();
        _allowAuthenticatedBrowserFixture = allowAuthenticatedBrowserFixture;
        _authenticatedMonitor = authenticatedMonitor;
        _aiApiKeyStore = aiApiKeyStore;
    }

    internal static BlackboxScenarioExecutor CreateAuthenticatedFixtureForTests(
        BlackboxOptions options,
        IBlackboxEvidenceStore evidence,
        IBlackboxTransport transport) =>
        new(options, evidence, transport, null, null, allowAuthenticatedBrowserFixture: true);

    public async Task<BlackboxExecutionOutcome> ExecuteAsync(
        BlackboxRunResult run,
        CancellationToken cancellationToken = default)
    {
        var cases = ResolveCases(run.ScenarioId);
        if (cases is null)
            return await BlockAsync(run, "SCENARIO_NOT_SUPPORTED", "当前黑盒执行器未登记该场景。", cancellationToken).ConfigureAwait(false);

        if (!_allowAuthenticatedBrowserFixture &&
            BlackboxCaseCatalog.FindScenario(run.ScenarioId)?.RequiresAuthenticatedBrowserSession == true)
        {
            var authenticated = _authenticatedMonitor is not null &&
                (await _authenticatedMonitor.ReadAsync(cancellationToken).ConfigureAwait(false)).IsAuthenticatedSessionUsable;
            if (!authenticated)
                return await BlockAsync(
                    run,
                    "AUTHENTICATED_BROWSER_SESSION_REQUIRED",
                    "该场景需要先通过认证浏览器 SSO/Django Session 门禁；未检测到可用认证 Session，未发送请求。",
                    cancellationToken).ConfigureAwait(false);
        }

        var isAiConnectivity = string.Equals(run.ScenarioId, BlackboxScenarioIds.AiConnectivity, StringComparison.OrdinalIgnoreCase);
        if ((!isAiConnectivity && !_options.HasFoundationAccess) ||
            (isAiConnectivity && (!_options.HasAiConnectivityAccess || _aiApiKeyStore is null || !_aiApiKeyStore.HasKey)))
        {
            var code = isAiConnectivity
                ? _options.AiConnectivityBlockedReason ?? "AI_API_KEY_NOT_CONFIGURED"
                : _options.FoundationBlockedReason ?? "FOUNDATION_NOT_READY";
            var message = isAiConnectivity
                ? "AI 服务连通性测试门禁未满足；本轮未访问目标服务。"
                : "黑盒目标访问门禁未满足；本轮未访问目标服务。";
            foreach (var item in cases)
            {
                await AddStepAsync(
                    run,
                    item,
                    new BlackboxValidationResult(
                        BlackboxRunState.BLOCKED,
                        code,
                        message,
                        []),
                    response: null,
                    durationMs: 0,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            return new BlackboxExecutionOutcome(BlackboxRunState.BLOCKED, code, message, code);
        }

        if ((string.Equals(run.ScenarioId, BlackboxScenarioIds.ReleaseContract, StringComparison.OrdinalIgnoreCase) ||
             IsSuiteScenario(run.ScenarioId)) &&
            !_options.HasReleaseMetadata)
        {
            const string code = "RELEASE_METADATA_NOT_CONFIGURED";
            const string message = "未配置批准的 Setup/Update 大小与 SHA-256；本轮未访问目标服务。";
            foreach (var item in cases)
            {
                await AddStepAsync(run, item, new BlackboxValidationResult(BlackboxRunState.BLOCKED, code, message, []),
                    response: null, durationMs: 0, cancellationToken).ConfigureAwait(false);
            }
            return new BlackboxExecutionOutcome(BlackboxRunState.BLOCKED, code, message, code);
        }

        var disabledCase = cases.FirstOrDefault(item => item.IsAllowed is not null && !item.IsAllowed(_options));
        if (disabledCase is not null)
        {
            var code = disabledCase.BlockedCode ?? "SCENARIO_CASE_NOT_ENABLED";
            var message = disabledCase.BlockedMessage ?? "该场景检查未启用；本轮未访问目标服务。";
            foreach (var item in cases)
            {
                await AddStepAsync(
                    run,
                    item,
                    new BlackboxValidationResult(BlackboxRunState.BLOCKED, code, message, []),
                    response: null,
                    durationMs: 0,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            return new BlackboxExecutionOutcome(BlackboxRunState.BLOCKED, code, message, code);
        }

        if (string.Equals(run.ScenarioId, BlackboxScenarioIds.CommandConcurrency, StringComparison.OrdinalIgnoreCase))
            return await ExecuteCommandConcurrencyAsync(run, cases, cancellationToken).ConfigureAwait(false);

        var outcomes = new List<BlackboxValidationResult>();
        var isFullCheckSuite = IsFullCheckSuite(run.ScenarioId);
        IReadOnlyDictionary<string, string>? commandOutputFields = null;
        string? orchestrationConversationId = null;
        var conversationsBefore = new HashSet<string>(StringComparer.Ordinal);
        var conversationBindingInvalid = false;
        string? conversationBindingFailureCode = null;
        string? conversationBindingFailureMessage = null;
        IReadOnlyList<string>? conversationBindingEvidence = null;
        var orchestrationSecondCommandId = _options.AiOrchestrationSecondCommandId;
        for (var caseIndex = 0; caseIndex < cases.Count; caseIndex++)
        {
            var item = cases[caseIndex];
            cancellationToken.ThrowIfCancellationRequested();

            if (!isFullCheckSuite && outcomes.Any(outcome => outcome.State is BlackboxRunState.FAILED or BlackboxRunState.INCONCLUSIVE or BlackboxRunState.ERROR))
            {
                var unknown = outcomes.Any(outcome => outcome.State is BlackboxRunState.INCONCLUSIVE or BlackboxRunState.ERROR);
                var blocked = new BlackboxValidationResult(
                    BlackboxRunState.BLOCKED,
                    unknown ? "PREVIOUS_RESULT_UNKNOWN" : "PREVIOUS_STAGE_NOT_PASSED",
                    unknown
                        ? "前一步未形成明确终态；按零重试规则未发送后续请求。"
                        : "前一步失败；按阶段停止规则未发送后续请求。",
                    []);
                outcomes.Add(blocked);
                await AddStepAsync(run, item, blocked, response: null, durationMs: 0, cancellationToken).ConfigureAwait(false);
                continue;
            }
            // The full-check suite owns the command-isolation card as well as
            // the ordinary single-command contract. Execute its four-case
            // block through the dedicated concurrent transport so the suite
            // does not silently downgrade the two command requests to a
            // serial loop. The helper persists all four steps and returns its
            // validations as the command-isolation component result.
            if (string.Equals(item.CaseId, "CC1-PRE-STATUS", StringComparison.Ordinal))
            {
                var concurrencyCases = cases.Skip(caseIndex).Take(CommandConcurrencyCasesCount).ToArray();
                var concurrencyOutcomes = await ExecuteCommandConcurrencyStepsAsync(
                    run, concurrencyCases, cancellationToken).ConfigureAwait(false);
                outcomes.AddRange(concurrencyOutcomes);
                caseIndex += CommandConcurrencyCasesCount - 1;
                continue;
            }
            var preconditionFailed = isFullCheckSuite
                ? !FullCheckPreconditionsPassed(item, run)
                : (IsSuiteScenario(run.ScenarioId)
                    ? outcomes.Skip(BlackboxCaseCatalog.FoundationCases.Count)
                    : outcomes).Any(outcome => outcome.State != BlackboxRunState.PASSED);
            if (item.RequiresPreviousPassed && preconditionFailed)
            {
                var blocked = new BlackboxValidationResult(
                    BlackboxRunState.BLOCKED,
                    "COMMAND_PRECONDITION_NOT_PASSED",
                    "前置检查未全部通过；未发送后续 Command 请求。",
                    []);
                outcomes.Add(blocked);
                await AddStepAsync(run, item, blocked, response: null, durationMs: 0, cancellationToken).ConfigureAwait(false);
                continue;
            }
            var request = item.BuildRequest(_options);
            if ((string.Equals(item.CaseId, "A1-P016-ORCHESTRATION", StringComparison.Ordinal) ||
                 string.Equals(item.CaseId, "A2-P016-ORCHESTRATION", StringComparison.Ordinal)) &&
                !string.IsNullOrWhiteSpace(orchestrationSecondCommandId))
            {
                request = request with
                {
                    JsonBody = request.JsonBody?.Replace("__SECOND_COMMAND_ID__", orchestrationSecondCommandId, StringComparison.Ordinal)
                };
            }
            request = PrepareRequest(request, run.ScenarioId);
            if (request.Path.Contains("<conversation_id>", StringComparison.Ordinal))
            {
                if (string.IsNullOrWhiteSpace(orchestrationConversationId))
                {
                    var blocked = new BlackboxValidationResult(BlackboxRunState.BLOCKED, "CONVERSATION_ID_NOT_AVAILABLE", "AI 响应未提供可验证的 conversation_id；未发送会话查询。", []);
                    outcomes.Add(blocked);
                    await AddStepAsync(run, item, blocked, response: null, durationMs: 0, cancellationToken).ConfigureAwait(false);
                    continue;
                }
                request = request with { Path = request.Path.Replace("<conversation_id>", Uri.EscapeDataString(orchestrationConversationId), StringComparison.Ordinal) };
            }
            var stopwatch = Stopwatch.StartNew();
            var response = await SendAsyncSafe(request, cancellationToken).ConfigureAwait(false);
            stopwatch.Stop();
            run.TargetAccessed = true;
            if (string.Equals(item.CaseId, "A2-P017-CONVERSATIONS-BEFORE", StringComparison.Ordinal))
                conversationsBefore = ExtractConversationIds(response.Body);
            if (string.Equals(item.CaseId, "A1-P016-ORCHESTRATION", StringComparison.Ordinal) ||
                string.Equals(item.CaseId, "A2-P016-ORCHESTRATION", StringComparison.Ordinal))
                TryExtractConversationId(response.Body, out orchestrationConversationId);
            if (string.Equals(item.CaseId, "A2-P017-CONVERSATIONS-AFTER", StringComparison.Ordinal) &&
                response.TransportSucceeded)
            {
                var conversationsAfter = ExtractConversationIds(response.Body);
                var added = conversationsAfter.Except(conversationsBefore, StringComparer.Ordinal).ToArray();
                conversationBindingFailureCode = "CONVERSATION_RECOVERY_NOT_UNIQUE";
                conversationBindingFailureMessage = "AI 流中的会话标识不是本轮唯一新增会话；未查询旧会话消息。";
                if (string.IsNullOrWhiteSpace(orchestrationConversationId))
                {
                    if (added.Length == 1) orchestrationConversationId = added[0];
                    else
                    {
                        conversationBindingInvalid = true;
                        if (added.Length == 0)
                        {
                            conversationBindingFailureCode = "CONVERSATION_NOT_CREATED";
                            conversationBindingFailureMessage = "AI 流已结束，但执行后会话列表没有新增会话；未查询旧会话消息。";
                        }
                    }
                }
                else if (conversationsBefore.Contains(orchestrationConversationId) ||
                         !added.Contains(orchestrationConversationId, StringComparer.Ordinal))
                {
                    conversationBindingInvalid = true;
                }
                if (conversationBindingInvalid)
                    conversationBindingEvidence =
                    [
                        $"conversations_before_count={conversationsBefore.Count}",
                        $"conversations_after_count={conversationsAfter.Count}",
                        $"conversations_added_count={added.Length}"
                    ];
            }
            var validation = BlackboxResponseValidator.Validate(
                item.CaseId,
                response,
                _options.ExpectedRevitVersion,
                _options.ExpectedSetupSizeBytes,
                _options.ExpectedSetupSha256,
                _options.ExpectedUpdateSizeBytes,
                _options.ExpectedUpdateSha256,
                commandOutputFields,
                orchestrationSecondCommandId,
                _options.ExpectedSkillPackageSizeBytes,
                _options.ExpectedSkillPackageSha256,
                _options.ExpectedSkillPackageFileName,
                _options.ExpectedSkillPackageContentType,
                orchestrationConversationId,
                requireFreshExecutorHeartbeat: _transport is AuthenticatedBrowserTransport,
                validationTimeUtc: DateTimeOffset.UtcNow);
            if (conversationBindingInvalid &&
                string.Equals(item.CaseId, "A2-P017-CONVERSATIONS-AFTER", StringComparison.Ordinal))
                validation = new BlackboxValidationResult(
                    BlackboxRunState.FAILED,
                    conversationBindingFailureCode ?? "CONVERSATION_RECOVERY_NOT_UNIQUE",
                    conversationBindingFailureMessage ?? "AI 流中的会话标识不是本轮唯一新增会话；未查询旧会话消息。",
                    validation.Assertions,
                    conversationBindingEvidence);
            if (validation.State == BlackboxRunState.PASSED &&
                string.Equals(item.CaseId, "E3-P011-REGISTRY", StringComparison.Ordinal) &&
                BlackboxResponseValidator.TryGetReadOnlyCommandOutputFields(response, out var registeredOutputFields))
                commandOutputFields = registeredOutputFields;
            if (validation.State == BlackboxRunState.PASSED &&
                string.Equals(run.ScenarioId, BlackboxScenarioIds.AiCommandOrchestration, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(item.CaseId, "E3-P011-REGISTRY", StringComparison.Ordinal) &&
                string.IsNullOrWhiteSpace(orchestrationSecondCommandId))
            {
                if (!BlackboxResponseValidator.TryGetApprovedSecondCommandId(response, out orchestrationSecondCommandId))
                {
                    validation = new BlackboxValidationResult(
                        BlackboxRunState.BLOCKED,
                        "SECOND_READONLY_COMMAND_NOT_APPROVED",
                        "Registry 中没有满足 online、registered、non-destructive、object schema 且无必填输入的第二只读 Command；未发送 AI 请求。",
                        validation.Assertions);
                }
            }
            outcomes.Add(validation);
            await AddStepAsync(run, item, validation, response, stopwatch.ElapsedMilliseconds, cancellationToken).ConfigureAwait(false);
        }

        var final = Summarize(outcomes, run.ScenarioId);
        return new BlackboxExecutionOutcome(final.State, final.Code, final.Message, final.State == BlackboxRunState.ERROR ? final.Code : null);
    }

    private static IReadOnlyList<BlackboxCase>? ResolveCases(string scenarioId) =>
        scenarioId.ToLowerInvariant() switch
        {
            var id when id == BlackboxScenarioIds.AcceptanceSuite => BlackboxCaseCatalog.AcceptanceSuiteCases,
            var id when id == BlackboxScenarioIds.FullCheckSuite => BlackboxCaseCatalog.FullCheckSuiteCases,
            var id when id == BlackboxScenarioIds.Foundation => BlackboxCaseCatalog.FoundationCases,
            var id when id == BlackboxScenarioIds.ReleaseContract => BlackboxCaseCatalog.ReleaseContractCases,
            var id when id == BlackboxScenarioIds.ExecutorReadOnly => BlackboxCaseCatalog.ExecutorReadOnlyCases,
            var id when id == BlackboxScenarioIds.CommandReadOnly => BlackboxCaseCatalog.CommandReadOnlyCases,
            var id when id == BlackboxScenarioIds.CommandConcurrency => BlackboxCaseCatalog.CommandConcurrencyCases,
            var id when id == BlackboxScenarioIds.SseNegative => BlackboxCaseCatalog.SseNegativeCases,
            var id when id == BlackboxScenarioIds.AiCommandOrchestration => BlackboxCaseCatalog.AiCommandOrchestrationCases,
            var id when id == BlackboxScenarioIds.RevitCommandSkillPackage => BlackboxCaseCatalog.RevitCommandSkillPackageCases,
            var id when id == BlackboxScenarioIds.AgentCommandSurface => BlackboxCaseCatalog.AgentCommandSurfaceCases,
            var id when id == BlackboxScenarioIds.AiConnectivity => BlackboxCaseCatalog.AiConnectivityCases,
            _ => null
        };

    private async Task<BlackboxExecutionOutcome> ExecuteCommandConcurrencyAsync(
        BlackboxRunResult run,
        IReadOnlyList<BlackboxCase> cases,
        CancellationToken cancellationToken)
    {
        var outcomes = await ExecuteCommandConcurrencyStepsAsync(run, cases, cancellationToken).ConfigureAwait(false);
        var final = Summarize(outcomes, run.ScenarioId);
        return new BlackboxExecutionOutcome(final.State, final.Code, final.Message,
            final.State == BlackboxRunState.ERROR ? final.Code : null);
    }

    private async Task<IReadOnlyList<BlackboxValidationResult>> ExecuteCommandConcurrencyStepsAsync(
        BlackboxRunResult run,
        IReadOnlyList<BlackboxCase> cases,
        CancellationToken cancellationToken)
    {
        var outcomes = new List<BlackboxValidationResult>();
        if (cases.Count < CommandConcurrencyCasesCount)
            throw new ArgumentException("Command concurrency suite requires four registered cases.", nameof(cases));
        string? secondCommandId = _options.AiOrchestrationSecondCommandId;
        var requireFreshExecutorHeartbeat = _transport is AuthenticatedBrowserTransport;
        for (var index = 0; index < 2; index++)
        {
            var item = cases[index];
            var stopwatch = Stopwatch.StartNew();
            var response = await SendAsyncSafe(
                PrepareRequest(item.BuildRequest(_options), run.ScenarioId), cancellationToken).ConfigureAwait(false);
            stopwatch.Stop();
            run.TargetAccessed |= response.TransportSucceeded;
            var validation = BlackboxResponseValidator.Validate(
                item.CaseId, response, _options.ExpectedRevitVersion,
                expectedSecondCommandId: secondCommandId,
                requireFreshExecutorHeartbeat: requireFreshExecutorHeartbeat,
                validationTimeUtc: DateTimeOffset.UtcNow);
            if (validation.State == BlackboxRunState.PASSED && index == 1 && string.IsNullOrWhiteSpace(secondCommandId) &&
                !BlackboxResponseValidator.TryGetApprovedSecondCommandId(response, out secondCommandId))
                validation = new BlackboxValidationResult(BlackboxRunState.BLOCKED,
                    "SECOND_READONLY_COMMAND_NOT_APPROVED",
                    "Registry 中没有第二个满足 online、registered、non-destructive 且无必填输入的只读 Command；未发送并发请求。",
                    validation.Assertions);
            outcomes.Add(validation);
            await AddStepAsync(run, item, validation, response, stopwatch.ElapsedMilliseconds, cancellationToken).ConfigureAwait(false);
            if (validation.State != BlackboxRunState.PASSED)
            {
                foreach (var blockedItem in cases.Skip(index + 1))
                {
                    var blocked = new BlackboxValidationResult(BlackboxRunState.BLOCKED,
                        validation.State is BlackboxRunState.INCONCLUSIVE or BlackboxRunState.ERROR
                            ? "PREVIOUS_RESULT_UNKNOWN" : "COMMAND_PRECONDITION_NOT_PASSED",
                        "并发探测前置检查未通过；未发送两个 Command 请求。", []);
                    outcomes.Add(blocked);
                    await AddStepAsync(run, blockedItem, blocked, null, 0, cancellationToken).ConfigureAwait(false);
                }
                return outcomes;
            }
        }

        var first = cases[2];
        var second = cases[3];
        var firstRequest = PrepareRequest(first.BuildRequest(_options), run.ScenarioId);
        var secondRequest = PrepareRequest(second.BuildRequest(_options), run.ScenarioId) with
        {
            JsonBody = second.BuildRequest(_options).JsonBody?.Replace("__SECOND_COMMAND_ID__", secondCommandId!, StringComparison.Ordinal)
        };
        ConcurrentCommandDispatch[] dispatches;
        if (_transport is IBlackboxConcurrentTransport concurrentTransport)
        {
            var startedAtUtc = DateTimeOffset.UtcNow;
            var stopwatch = Stopwatch.StartNew();
            var batchResponses = await SendConcurrentSafeAsync(
                concurrentTransport,
                [firstRequest, secondRequest],
                cancellationToken).ConfigureAwait(false);
            stopwatch.Stop();
            var completedAtUtc = DateTimeOffset.UtcNow;
            dispatches = batchResponses.Select(response => new ConcurrentCommandDispatch(
                response, startedAtUtc, completedAtUtc, stopwatch.ElapsedMilliseconds)).ToArray();
            if (dispatches.Length != 2)
            {
                var invalid = new BlackboxResponse(false, null, null, 0, string.Empty,
                    "AUTHENTICATED_BROWSER_TRANSPORT_FAILED", "InvalidConcurrentResponseCount");
                dispatches = [
                    new(invalid, startedAtUtc, completedAtUtc, stopwatch.ElapsedMilliseconds),
                    new(invalid, startedAtUtc, completedAtUtc, stopwatch.ElapsedMilliseconds)
                ];
            }
        }
        else
        {
            // Test doubles and non-browser transports retain the generic
            // simultaneous dispatch path. The authenticated production
            // transport uses one shared browser context above.
            var dispatchGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var firstTask = Task.Run(() => DispatchConcurrentCommandAsync(firstRequest, dispatchGate.Task, cancellationToken), CancellationToken.None);
            var secondTask = Task.Run(() => DispatchConcurrentCommandAsync(secondRequest, dispatchGate.Task, cancellationToken), CancellationToken.None);
            dispatchGate.TrySetResult();
            dispatches = await Task.WhenAll(firstTask, secondTask).ConfigureAwait(false);
        }
        var responses = dispatches.Select(dispatch => dispatch.Response).ToArray();
        var items = new[] { first, second };
        var validations = responses.Select((response, index) =>
            BlackboxResponseValidator.Validate(items[index].CaseId, response)).ToArray();
        var requestIds = responses.Select(response => TryReadRequestId(response.Body)).ToArray();

        if (validations.All(value => value.State == BlackboxRunState.PASSED) &&
            (requestIds.Any(string.IsNullOrWhiteSpace) || string.Equals(requestIds[0], requestIds[1], StringComparison.Ordinal)))
            validations[1] = new BlackboxValidationResult(BlackboxRunState.FAILED,
                "COMMAND_RESULTS_NOT_ISOLATED", "两个 Command 未返回独立 request_id，结果隔离校验失败。", validations[1].Assertions);

        var resultFingerprints = responses.Select(response => TryReadResultContentFingerprint(response.Body)).ToArray();
        if (!string.IsNullOrWhiteSpace(requestIds[0]) && !string.IsNullOrWhiteSpace(requestIds[1]) &&
            !string.Equals(requestIds[0], requestIds[1], StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(resultFingerprints[0]) &&
            string.Equals(resultFingerprints[0], resultFingerprints[1], StringComparison.Ordinal))
        {
            validations[1] = WithConcurrencyFailure(
                validations[1],
                "COMMAND_RESULT_CONTENT_REUSED",
                "两个不同 request_id 返回了完全相同的结果内容指纹，无法证明命令/结果隔离。",
                "result_content_isolated");
        }

        var executionWindows = responses.Select(response => TryReadExecutionWindow(response.Body)).ToArray();
        var timingAvailable = executionWindows.All(window => window is not null);
        if (timingAvailable && ExecutionWindowsOverlap(executionWindows[0]!.Value, executionWindows[1]!.Value))
        {
            validations[1] = WithConcurrencyFailure(
                validations[1],
                "COMMAND_EXECUTION_WINDOWS_OVERLAP",
                "服务端可靠执行时间字段显示同设备 Command 执行区间重叠。",
                "same_device_execution_non_overlapping");
        }

        for (var index = 0; index < items.Length; index++)
        {
            var executionEvidence = new List<string>
            {
                "command_id_fingerprint=" + Fingerprint(ReadCommandId(items[index].BuildRequest(_options).JsonBody) ?? string.Empty),
                "client_dispatch_started_at_utc=" + dispatches[index].StartedAtUtc.ToString("O"),
                "client_completed_at_utc=" + dispatches[index].CompletedAtUtc.ToString("O"),
                "execution_timing_available=" + timingAvailable.ToString().ToLowerInvariant()
            };
            if (executionWindows[index] is { } window)
            {
                executionEvidence.Add("execution_started_at_utc=" + window.StartedAtUtc.ToString("O"));
                executionEvidence.Add("execution_completed_at_utc=" + window.CompletedAtUtc.ToString("O"));
            }
            validations[index] = validations[index] with
            {
                Evidence = (validations[index].Evidence ?? []).Concat(executionEvidence).ToArray()
            };
            outcomes.Add(validations[index]);
            run.TargetAccessed |= responses[index].TransportSucceeded;
            await AddStepAsync(run, items[index], validations[index], responses[index], dispatches[index].DurationMs,
                cancellationToken, dispatches[index].StartedAtUtc, dispatches[index].CompletedAtUtc).ConfigureAwait(false);
        }
        return outcomes;
    }

    private static string? TryReadRequestId(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.TryGetProperty("request_id", out var requestId) && requestId.ValueKind == JsonValueKind.String
                ? requestId.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<ConcurrentCommandDispatch> DispatchConcurrentCommandAsync(
        BlackboxRequest request,
        Task dispatchGate,
        CancellationToken cancellationToken)
    {
        await dispatchGate.ConfigureAwait(false);
        var startedAtUtc = DateTimeOffset.UtcNow;
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var response = await _transport.SendAsync(request, cancellationToken).ConfigureAwait(false);
            stopwatch.Stop();
            return new ConcurrentCommandDispatch(response, startedAtUtc, DateTimeOffset.UtcNow, stopwatch.ElapsedMilliseconds);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            stopwatch.Stop();
            return new ConcurrentCommandDispatch(
                new BlackboxResponse(false, null, null, 0, string.Empty, "TRANSPORT_UNHANDLED_EXCEPTION", exception.GetType().Name),
                startedAtUtc,
                DateTimeOffset.UtcNow,
                stopwatch.ElapsedMilliseconds);
        }
    }

    // A transport implementation is expected to convert environmental
    // failures into BlackboxResponse values. Keep the runner fail-closed when
    // a process/profile permission error escapes that boundary (for example,
    // a transient UnauthorizedAccessException while launching the browser
    // bridge). The step is then recorded as ERROR and subsequent stages are
    // blocked by the normal zero-retry rules instead of aborting the run with
    // an empty evidence set.
    private async Task<BlackboxResponse> SendAsyncSafe(
        BlackboxRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _transport.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return new BlackboxResponse(
                false,
                null,
                null,
                0,
                string.Empty,
                "TRANSPORT_UNHANDLED_EXCEPTION",
                BlackboxRedactor.FixedExceptionType(exception.GetType().Name));
        }
    }

    private static async Task<IReadOnlyList<BlackboxResponse>> SendConcurrentSafeAsync(
        IBlackboxConcurrentTransport transport,
        IReadOnlyList<BlackboxRequest> requests,
        CancellationToken cancellationToken)
    {
        try
        {
            return await transport.SendConcurrentAsync(requests, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            var failure = new BlackboxResponse(
                false,
                null,
                null,
                0,
                string.Empty,
                "TRANSPORT_UNHANDLED_EXCEPTION",
                BlackboxRedactor.FixedExceptionType(exception.GetType().Name));
            return [failure, failure];
        }
    }

    private static BlackboxRequest PrepareRequest(BlackboxRequest request, string scenarioId)
    {
        var requiresBrowser = BlackboxCaseCatalog.FindScenario(scenarioId)?.RequiresAuthenticatedBrowserSession == true;
        // Keep public landing/download checks on stateless HTTP while routing
        // protected API calls through the browser-owned Django Session.
        return request with
        {
            UseAuthenticatedBrowserSession = requiresBrowser &&
                request.Path.StartsWith("/api/", StringComparison.Ordinal)
        };
    }

    private static BlackboxValidationResult WithConcurrencyFailure(
        BlackboxValidationResult current,
        string code,
        string message,
        string assertionName) =>
        new(BlackboxRunState.FAILED, code, message,
            current.Assertions.Concat([new BlackboxAssertionSummary { Name = assertionName, Passed = false }]).ToArray(),
            current.Evidence);

    private static string? TryReadResultContentFingerprint(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty("result", out var result) ||
                !result.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
                return null;
            return Fingerprint(content.GetRawText());
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? ReadCommandId(string? jsonBody)
    {
        if (string.IsNullOrWhiteSpace(jsonBody)) return null;
        try
        {
            using var document = JsonDocument.Parse(jsonBody);
            return document.RootElement.TryGetProperty("command_id", out var commandId) && commandId.ValueKind == JsonValueKind.String
                ? commandId.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static ExecutionWindow? TryReadExecutionWindow(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            var result = root.TryGetProperty("result", out var nestedResult) && nestedResult.ValueKind == JsonValueKind.Object
                ? nestedResult : root;
            if (!result.TryGetProperty("execution_started_at_utc", out var started) ||
                !result.TryGetProperty("completed_at_utc", out var completed) ||
                started.ValueKind != JsonValueKind.String || completed.ValueKind != JsonValueKind.String ||
                !DateTimeOffset.TryParse(started.GetString(), out var startedAtUtc) ||
                !DateTimeOffset.TryParse(completed.GetString(), out var completedAtUtc) ||
                completedAtUtc < startedAtUtc)
                return null;
            return new ExecutionWindow(startedAtUtc, completedAtUtc);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool ExecutionWindowsOverlap(ExecutionWindow first, ExecutionWindow second) =>
        first.StartedAtUtc < second.CompletedAtUtc && second.StartedAtUtc < first.CompletedAtUtc;

    private static string Fingerprint(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant()[..12];

    private readonly record struct ConcurrentCommandDispatch(
        BlackboxResponse Response,
        DateTimeOffset StartedAtUtc,
        DateTimeOffset CompletedAtUtc,
        long DurationMs);

    private readonly record struct ExecutionWindow(DateTimeOffset StartedAtUtc, DateTimeOffset CompletedAtUtc);

    private static bool TryExtractConversationId(string body, out string? conversationId)
    {
        for (var pass = 0; pass < 3; pass++)
        {
            var normalized = body.Replace("\\\\\"", "\"", StringComparison.Ordinal);
            if (string.Equals(normalized, body, StringComparison.Ordinal)) break;
            body = normalized;
        }
        // Only inspect structured SSE metadata.  Scanning the whole stream
        // can mistake assistant prose (for example, a sentence mentioning
        // `conversation_id` or an unrelated UUID) for the product's binding.
        foreach (var block in Regex.Split(body ?? string.Empty, @"\n\s*\n"))
        {
            var eventMatch = Regex.Match(block, @"(?im)^\s*event\s*:\s*(?<name>[A-Za-z0-9_./:-]+)");
            var eventName = eventMatch.Success ? eventMatch.Groups["name"].Value : string.Empty;
            if (eventName.Equals("assistant", StringComparison.OrdinalIgnoreCase) ||
                eventName.Equals("text", StringComparison.OrdinalIgnoreCase))
                continue;
            var data = string.Join("\n", Regex.Matches(block, @"(?im)^\s*data\s*:\s?(?<line>.*)$")
                .Select(match => match.Groups["line"].Value));
            if (TryParseConversationIdJson(data, out conversationId))
                return true;
            if (eventName.Equals("conversation", StringComparison.OrdinalIgnoreCase) ||
                eventName.Equals("conversation_id", StringComparison.OrdinalIgnoreCase) ||
                eventName.Equals("conversationId", StringComparison.OrdinalIgnoreCase) ||
                eventName.Equals("done", StringComparison.OrdinalIgnoreCase) ||
                eventName.Equals("terminal", StringComparison.OrdinalIgnoreCase) ||
                eventName.Equals("end", StringComparison.OrdinalIgnoreCase))
            {
                var match = Regex.Match(data,
                    "(?i)[\\\"']?(?:conversation_id|conversationId)[\\\"']?\\s*[:=]\\s*[\\\"']?(?<id>[A-Za-z0-9._:-]{1,128})");
                if (match.Success)
                {
                    conversationId = match.Groups["id"].Value;
                    return true;
                }
            }
        }

        // Keep compatibility with a non-SSE JSON envelope, but still require
        // a real conversation key instead of a broad UUID/text match.
        if (TryParseConversationIdJson(body, out conversationId))
            return true;
        conversationId = null;
        return false;
    }

    private static bool TryParseConversationIdJson(string? body, out string? conversationId)
    {
        conversationId = null;
        if (string.IsNullOrWhiteSpace(body)) return false;
        try
        {
            using var document = JsonDocument.Parse(body);
            return TryFindConversationId(document.RootElement, conversationItem: false, out conversationId);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryFindConversationId(JsonElement value, bool conversationItem, out string? conversationId)
    {
        conversationId = null;
        if (value.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in value.EnumerateObject())
            {
                if ((property.NameEquals("conversation_id") || property.NameEquals("conversationId") ||
                     conversationItem && property.NameEquals("id")) &&
                    property.Value.ValueKind == JsonValueKind.String &&
                    property.Value.GetString() is { Length: > 0 and <= 128 } id)
                {
                    conversationId = id;
                    return true;
                }

                var nestedConversation = property.NameEquals("conversation") && property.Value.ValueKind == JsonValueKind.Object;
                var nestedCollection = (property.NameEquals("conversations") || property.NameEquals("items")) &&
                                       property.Value.ValueKind == JsonValueKind.Array;
                if (nestedConversation)
                {
                    if (TryFindConversationId(property.Value, conversationItem: true, out conversationId)) return true;
                }
                else if (nestedCollection)
                {
                    foreach (var item in property.Value.EnumerateArray())
                        if (TryFindConversationId(item, conversationItem: true, out conversationId)) return true;
                }
                else if (TryFindConversationId(property.Value, conversationItem: false, out conversationId))
                {
                    return true;
                }
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
                if (TryFindConversationId(item, conversationItem, out conversationId)) return true;
        }
        return false;
    }

    private static HashSet<string> ExtractConversationIds(string body)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            using var document = JsonDocument.Parse(body);
            Walk(document.RootElement, ids, false);
        }
        catch (JsonException)
        {
            foreach (Match match in Regex.Matches(body ?? string.Empty,
                         "(?i)[\\\"']?(?:conversation_id|conversationId)[\\\"']?\\s*[:=]\\s*[\\\"']?(?<id>[A-Za-z0-9._:-]{1,128})"))
                ids.Add(match.Groups["id"].Value);
        }
        return ids;

        static void Walk(JsonElement value, HashSet<string> collected, bool conversationItem)
        {
            if (value.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in value.EnumerateObject())
                {
                    if ((property.NameEquals("conversation_id") || property.NameEquals("conversationId") ||
                         conversationItem && property.NameEquals("id")) &&
                        property.Value.ValueKind == JsonValueKind.String && property.Value.GetString() is { Length: > 0 } id && id.Length <= 128)
                        collected.Add(id);
                    else if ((property.NameEquals("conversations") || property.NameEquals("items")) && property.Value.ValueKind == JsonValueKind.Array)
                        foreach (var item in property.Value.EnumerateArray()) Walk(item, collected, true);
                    else Walk(property.Value, collected, false);
                }
            }
            else if (value.ValueKind == JsonValueKind.Array)
                foreach (var item in value.EnumerateArray()) Walk(item, collected, conversationItem);
        }
    }

    private async Task<BlackboxExecutionOutcome> BlockAsync(
        BlackboxRunResult run,
        string code,
        string message,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        run.Steps.Add(new BlackboxStepResult
        {
            StepId = "scenario-dispatch",
            CaseId = "SCENARIO",
            State = BlackboxRunState.BLOCKED,
            StartedAtUtc = now,
            EndedAtUtc = now,
            DurationMs = 0,
            ObservedCode = code,
            Message = message
        });
        run.ObservedCode = code;
        run.Message = message;
        await _evidence.AppendEventAsync(
            run.RunId,
            new BlackboxRunEvent(now, "step.completed", "scenario-dispatch", BlackboxRunState.BLOCKED, code, message),
            cancellationToken).ConfigureAwait(false);
        await _evidence.WriteResultAsync(run, cancellationToken).ConfigureAwait(false);
        LogStepCompleted(run, run.Steps[^1]);
        return new BlackboxExecutionOutcome(BlackboxRunState.BLOCKED, code, message, code);
    }

    private async Task AddStepAsync(
        BlackboxRunResult run,
        BlackboxCase item,
        BlackboxValidationResult validation,
        BlackboxResponse? response,
        long? durationMs,
        CancellationToken cancellationToken,
        DateTimeOffset? startedAtUtc = null,
        DateTimeOffset? endedAtUtc = null)
    {
        var now = DateTimeOffset.UtcNow;
        var step = new BlackboxStepResult
        {
            StepId = item.CaseId.ToLowerInvariant(),
            CaseId = item.CaseId,
            State = validation.State,
            StartedAtUtc = startedAtUtc ?? now,
            EndedAtUtc = endedAtUtc ?? now,
            DurationMs = durationMs ?? 0,
            Method = item.Method.Method,
            Path = BlackboxRedactor.RedactPath(item.DisplayPath, _options.TestDeviceId),
            HttpStatus = response?.StatusCode,
            ContentType = response?.ContentType,
            ResponseBytes = response?.ResponseBytes,
            ObservedCode = validation.Code,
            Message = validation.Message,
            Assertions = validation.Assertions.ToList(),
            Evidence = validation.Evidence?.ToList() ?? []
        };
        run.Steps.Add(step);
        run.ObservedCode = validation.Code;
        run.Message = validation.Message;
        run.TargetAccessed |= response is not null && response.TransportSucceeded;
        await _evidence.AppendEventAsync(
            run.RunId,
            new BlackboxRunEvent(
                now,
                "step.completed",
                item.CaseId.ToLowerInvariant(),
                validation.State,
                validation.Code,
                validation.Message),
            cancellationToken).ConfigureAwait(false);
        await _evidence.WriteResultAsync(run, cancellationToken).ConfigureAwait(false);
        LogStepCompleted(run, step);
    }

    private void LogStepCompleted(BlackboxRunResult run, BlackboxStepResult step)
    {
        _metrics.RecordStepCompleted(step.State);
        _logger.LogInformation(
            OperationalEventIds.StepCompleted,
            "Blackbox step completed. run_id={run_id} scenario_id={scenario_id} case_id={case_id} step_id={step_id} state={state} duration_ms={duration_ms} observed_code={observed_code} http_status={http_status}",
            run.RunId,
            run.ScenarioId,
            step.CaseId,
            step.StepId,
            step.State,
            step.DurationMs ?? 0,
            step.ObservedCode,
            step.HttpStatus);
    }

    private static (BlackboxRunState State, string Code, string Message) Summarize(
        IReadOnlyList<BlackboxValidationResult> outcomes,
        string scenarioId)
    {
        var isSuite = IsSuiteScenario(scenarioId);
        var isFullCheckSuite = string.Equals(scenarioId, BlackboxScenarioIds.FullCheckSuite, StringComparison.OrdinalIgnoreCase);
        var codePrefix = isFullCheckSuite
            ? "FULL_CHECK_SUITE"
            : isSuite
            ? "ACCEPTANCE_SUITE"
            : string.Equals(scenarioId, BlackboxScenarioIds.ExecutorReadOnly, StringComparison.OrdinalIgnoreCase)
                ? "EXECUTOR"
            : string.Equals(scenarioId, BlackboxScenarioIds.ReleaseContract, StringComparison.OrdinalIgnoreCase)
                ? "RELEASE"
            : string.Equals(scenarioId, BlackboxScenarioIds.CommandReadOnly, StringComparison.OrdinalIgnoreCase)
                ? "COMMAND"
            : string.Equals(scenarioId, BlackboxScenarioIds.CommandConcurrency, StringComparison.OrdinalIgnoreCase)
                ? "COMMAND_CONCURRENCY"
            : string.Equals(scenarioId, BlackboxScenarioIds.SseNegative, StringComparison.OrdinalIgnoreCase)
                ? "SSE"
            : string.Equals(scenarioId, BlackboxScenarioIds.AiCommandOrchestration, StringComparison.OrdinalIgnoreCase)
                ? "AI_COMMAND"
            : string.Equals(scenarioId, BlackboxScenarioIds.RevitCommandSkillPackage, StringComparison.OrdinalIgnoreCase)
                ? "SKILL_PACKAGE"
            : string.Equals(scenarioId, BlackboxScenarioIds.AgentCommandSurface, StringComparison.OrdinalIgnoreCase)
                ? "AGENT_COMMAND_SURFACE"
            : string.Equals(scenarioId, BlackboxScenarioIds.AiConnectivity, StringComparison.OrdinalIgnoreCase)
                ? "AI_CONNECTIVITY"
                : "FOUNDATION";
        var label = isFullCheckSuite ? "完整检查 suite" : isSuite ? "主线 suite" : codePrefix switch
        {
            "EXECUTOR" => "Executor",
            "RELEASE" => "Release",
            "COMMAND" => "Command",
            "COMMAND_CONCURRENCY" => "Command concurrency",
            "SSE" => "SSE",
            "AI_COMMAND" => "AI Command",
            "SKILL_PACKAGE" => "Skill package",
            "AGENT_COMMAND_SURFACE" => "Agent/Command surface",
            "AI_CONNECTIVITY" => "AI 服务连通性",
            _ => "Foundation"
        };
        if (outcomes.Any(item => item.State == BlackboxRunState.ERROR))
            return (BlackboxRunState.ERROR, $"{codePrefix}_RUNNER_ERROR", "黑盒执行器自身发生错误。");
        if (outcomes.Any(item => item.State == BlackboxRunState.INCONCLUSIVE))
            return (BlackboxRunState.INCONCLUSIVE, $"{codePrefix}_RESULT_INCONCLUSIVE", $"至少一个 {label} 用例未形成明确终态，未执行自动重试。");
        if (outcomes.Any(item => item.State == BlackboxRunState.FAILED))
            return (BlackboxRunState.FAILED, $"{codePrefix}_CONTRACT_FAILED", $"至少一个 {label} 用例返回了不符合清单的结果。");
        if (outcomes.Any(item => item.State == BlackboxRunState.BLOCKED))
            return (BlackboxRunState.BLOCKED, $"{codePrefix}_BLOCKED", $"至少一个 {label} 用例被安全门阻断。");
        return string.Equals(scenarioId, BlackboxScenarioIds.AcceptanceSuite, StringComparison.OrdinalIgnoreCase)
            ? (BlackboxRunState.PASSED, "ACCEPTANCE_SUITE_ALL_PASSED", "Foundation、Release、Executor 与固定 Command 主线检查全部满足局部契约；本结论不替代完整切流验收。")
            : string.Equals(scenarioId, BlackboxScenarioIds.FullCheckSuite, StringComparison.OrdinalIgnoreCase)
            ? (BlackboxRunState.PASSED, "FULL_CHECK_SUITE_ALL_PASSED", "八项公开检查均在同一完整检查批次中满足各自局部契约；本结论不替代完整切流验收。")
            : string.Equals(scenarioId, BlackboxScenarioIds.ExecutorReadOnly, StringComparison.OrdinalIgnoreCase)
                ? (BlackboxRunState.PASSED, "EXECUTOR_V3_ALL_PASSED", "P0-10～P0-11 全部满足正式 Executor 与 Registry 只读契约。")
            : string.Equals(scenarioId, BlackboxScenarioIds.ReleaseContract, StringComparison.OrdinalIgnoreCase)
                ? (BlackboxRunState.PASSED, "RELEASE_V1_ALL_PASSED", "P0-06～P0-09 全部满足 2.0.11 发布契约。")
            : string.Equals(scenarioId, BlackboxScenarioIds.CommandReadOnly, StringComparison.OrdinalIgnoreCase)
                ? (BlackboxRunState.PASSED, "COMMAND_V3_ALL_PASSED", "Executor/Registry 前置和固定只读执行均满足契约。")
            : string.Equals(scenarioId, BlackboxScenarioIds.CommandConcurrency, StringComparison.OrdinalIgnoreCase)
                ? (BlackboxRunState.PASSED, "COMMAND_CONCURRENCY_ALL_PASSED", "两个同设备只读 Command 请求形成独立成功终态；产品侧串行时序需结合协议时间字段复核。")
                : string.Equals(scenarioId, BlackboxScenarioIds.SseNegative, StringComparison.OrdinalIgnoreCase)
                    ? (BlackboxRunState.PASSED, "SSE_NEGATIVE_ALL_PASSED", "SSE OPTIONS、空请求和非法 JSON 均安全终止。")
                : string.Equals(scenarioId, BlackboxScenarioIds.AiCommandOrchestration, StringComparison.OrdinalIgnoreCase)
                    ? (BlackboxRunState.PASSED, "AI_COMMAND_ORCHESTRATION_ALL_PASSED", "AI 对话成功串行编排两个只读 Command，并形成 assistant 与 terminal 终态。")
                : string.Equals(scenarioId, BlackboxScenarioIds.RevitCommandSkillPackage, StringComparison.OrdinalIgnoreCase)
                    ? (BlackboxRunState.PASSED, "SKILL_PACKAGE_ALL_PASSED", "Revit 命令开发技能包下载接口满足固定 ZIP 契约。")
                : string.Equals(scenarioId, BlackboxScenarioIds.AgentCommandSurface, StringComparison.OrdinalIgnoreCase)
                    ? (BlackboxRunState.PASSED, "AGENT_COMMAND_SURFACE_ALL_PASSED", "Agent action、Command 查询和兼容下载拒绝面满足 plan2 固定契约。")
                    : (BlackboxRunState.PASSED, "FOUNDATION_V3_ALL_PASSED", "公开入口、Floating 禁止缓存与 health 检查全部满足 Foundation v3 契约。");
    }

    private static bool IsSuiteScenario(string? scenarioId) =>
        string.Equals(scenarioId, BlackboxScenarioIds.AcceptanceSuite, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(scenarioId, BlackboxScenarioIds.FullCheckSuite, StringComparison.OrdinalIgnoreCase);

    private static bool IsFullCheckSuite(string? scenarioId) =>
        string.Equals(scenarioId, BlackboxScenarioIds.FullCheckSuite, StringComparison.OrdinalIgnoreCase);

    private static bool FullCheckPreconditionsPassed(BlackboxCase item, BlackboxRunResult run)
    {
        var requiredCaseIds = item.CaseId switch
        {
            "C3-P012-EXECUTE" or "A2-P016-ORCHESTRATION" =>
                new[] { "E3-P010-STATUS", "E3-P011-REGISTRY" },
            _ => Array.Empty<string>()
        };

        return requiredCaseIds.All(caseId =>
            run.Steps.FirstOrDefault(step => string.Equals(step.CaseId, caseId, StringComparison.Ordinal))?.State ==
            BlackboxRunState.PASSED);
    }
}
