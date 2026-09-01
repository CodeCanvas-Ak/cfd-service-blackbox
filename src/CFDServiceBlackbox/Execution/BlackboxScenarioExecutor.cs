using CFDServiceBlackbox.Configuration;
using CFDServiceBlackbox.Models;
using CFDServiceBlackbox.Observability;
using CFDServiceBlackbox.Security;
using CFDServiceBlackbox.Storage;
using CFDServiceBlackbox.Transport;
using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;

namespace CFDServiceBlackbox.Execution;

public sealed class BlackboxScenarioExecutor
{
    private readonly BlackboxOptions _options;
    private readonly IBlackboxEvidenceStore _evidence;
    private readonly IBlackboxTransport _transport;
    private readonly ILogger<BlackboxScenarioExecutor> _logger;
    private readonly OperationalMetrics _metrics;

    public BlackboxScenarioExecutor(
        BlackboxOptions options,
        IBlackboxEvidenceStore evidence,
        IBlackboxTransport transport,
        ILogger<BlackboxScenarioExecutor>? logger = null,
        OperationalMetrics? metrics = null)
    {
        _options = options;
        _evidence = evidence;
        _transport = transport;
        _logger = logger ?? NullLogger<BlackboxScenarioExecutor>.Instance;
        _metrics = metrics ?? new OperationalMetrics();
    }

    public async Task<BlackboxExecutionOutcome> ExecuteAsync(
        BlackboxRunResult run,
        CancellationToken cancellationToken = default)
    {
        var cases = ResolveCases(run.ScenarioId);
        if (cases is null)
            return await BlockAsync(run, "SCENARIO_NOT_SUPPORTED", "当前黑盒执行器未登记该场景。", cancellationToken).ConfigureAwait(false);

        if (!_options.HasFoundationAccess)
        {
            var code = _options.FoundationBlockedReason ?? "FOUNDATION_NOT_READY";
            var message = "黑盒目标访问门禁未满足；本轮未访问目标服务。";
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
             string.Equals(run.ScenarioId, BlackboxScenarioIds.AcceptanceSuite, StringComparison.OrdinalIgnoreCase)) &&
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

        var outcomes = new List<BlackboxValidationResult>();
        IReadOnlyDictionary<string, string>? commandOutputFields = null;
        string? orchestrationConversationId = null;
        var orchestrationSecondCommandId = _options.AiOrchestrationSecondCommandId;
        foreach (var item in cases)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (outcomes.Any(outcome => outcome.State is BlackboxRunState.INCONCLUSIVE or BlackboxRunState.ERROR))
            {
                var blocked = new BlackboxValidationResult(
                    BlackboxRunState.BLOCKED,
                    "PREVIOUS_RESULT_UNKNOWN",
                    "前一步未形成明确终态；按零重试规则未发送后续请求。",
                    []);
                outcomes.Add(blocked);
                await AddStepAsync(run, item, blocked, response: null, durationMs: 0, cancellationToken).ConfigureAwait(false);
                continue;
            }
            var preconditionOutcomes = string.Equals(run.ScenarioId, BlackboxScenarioIds.AcceptanceSuite, StringComparison.OrdinalIgnoreCase)
                ? outcomes.Skip(BlackboxCaseCatalog.FoundationCases.Count)
                : outcomes;
            if (item.RequiresPreviousPassed && preconditionOutcomes.Any(outcome => outcome.State != BlackboxRunState.PASSED))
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
            if (string.Equals(item.CaseId, "A1-P016-ORCHESTRATION", StringComparison.Ordinal) &&
                !string.IsNullOrWhiteSpace(orchestrationSecondCommandId))
            {
                request = request with
                {
                    JsonBody = request.JsonBody?.Replace("__SECOND_COMMAND_ID__", orchestrationSecondCommandId, StringComparison.Ordinal)
                };
            }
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
            var response = await _transport.SendAsync(request, cancellationToken).ConfigureAwait(false);
            stopwatch.Stop();
            run.TargetAccessed = true;
            if (string.Equals(item.CaseId, "A1-P016-ORCHESTRATION", StringComparison.Ordinal))
                TryExtractConversationId(response.Body, out orchestrationConversationId);
            var validation = BlackboxResponseValidator.Validate(
                item.CaseId,
                response,
                _options.ExpectedRevitVersion,
                _options.ExpectedExecutorVersion,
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
                orchestrationConversationId);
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
            var id when id == BlackboxScenarioIds.Foundation => BlackboxCaseCatalog.FoundationCases,
            var id when id == BlackboxScenarioIds.ReleaseContract => BlackboxCaseCatalog.ReleaseContractCases,
            var id when id == BlackboxScenarioIds.ExecutorReadOnly => BlackboxCaseCatalog.ExecutorReadOnlyCases,
            var id when id == BlackboxScenarioIds.CommandReadOnly => BlackboxCaseCatalog.CommandReadOnlyCases,
            var id when id == BlackboxScenarioIds.SseNegative => BlackboxCaseCatalog.SseNegativeCases,
            var id when id == BlackboxScenarioIds.AiCommandOrchestration => BlackboxCaseCatalog.AiCommandOrchestrationCases,
            var id when id == BlackboxScenarioIds.RevitCommandSkillPackage => BlackboxCaseCatalog.RevitCommandSkillPackageCases,
            _ => null
        };

    private static bool TryExtractConversationId(string body, out string? conversationId)
    {
        for (var pass = 0; pass < 3; pass++)
        {
            var normalized = body.Replace("\\\\\"", "\"", StringComparison.Ordinal);
            if (string.Equals(normalized, body, StringComparison.Ordinal)) break;
            body = normalized;
        }
        var match = Regex.Match(body ?? string.Empty, "(?i)[\\\"']?(?:conversation_id|conversationId)[\\\"']?\\s*[:=]\\s*[\\\"']?(?<id>[A-Za-z0-9._:-]{1,128})");
        if (!match.Success)
            match = Regex.Match(body ?? string.Empty, "(?i)[\\\"']?conversation[\\\"']?\\s*[:=]\\s*\\{[^{}]{0,400}?[\\\"']?id[\\\"']?\\s*[:=]\\s*[\\\"']?(?<id>[A-Za-z0-9._:-]{1,128})");
        if (!match.Success)
            match = Regex.Match(body ?? string.Empty, "(?i)conversation.{0,160}?(?<id>[0-9a-f]{8}-[0-9a-f]{4}-[1-5][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12})");
        conversationId = match.Success ? match.Groups["id"].Value : null;
        return match.Success;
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
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var step = new BlackboxStepResult
        {
            StepId = item.CaseId.ToLowerInvariant(),
            CaseId = item.CaseId,
            State = validation.State,
            StartedAtUtc = now,
            EndedAtUtc = now,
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
        var isSuite = string.Equals(scenarioId, BlackboxScenarioIds.AcceptanceSuite, StringComparison.OrdinalIgnoreCase);
        var codePrefix = isSuite
            ? "ACCEPTANCE_SUITE"
            : string.Equals(scenarioId, BlackboxScenarioIds.ExecutorReadOnly, StringComparison.OrdinalIgnoreCase)
                ? "EXECUTOR"
            : string.Equals(scenarioId, BlackboxScenarioIds.ReleaseContract, StringComparison.OrdinalIgnoreCase)
                ? "RELEASE"
            : string.Equals(scenarioId, BlackboxScenarioIds.CommandReadOnly, StringComparison.OrdinalIgnoreCase)
                ? "COMMAND"
            : string.Equals(scenarioId, BlackboxScenarioIds.SseNegative, StringComparison.OrdinalIgnoreCase)
                ? "SSE"
            : string.Equals(scenarioId, BlackboxScenarioIds.AiCommandOrchestration, StringComparison.OrdinalIgnoreCase)
                ? "AI_COMMAND"
            : string.Equals(scenarioId, BlackboxScenarioIds.RevitCommandSkillPackage, StringComparison.OrdinalIgnoreCase)
                ? "SKILL_PACKAGE"
                : "FOUNDATION";
        var label = isSuite ? "主线 suite" : codePrefix switch
        {
            "EXECUTOR" => "Executor",
            "RELEASE" => "Release",
            "COMMAND" => "Command",
            "SSE" => "SSE",
            "AI_COMMAND" => "AI Command",
            "SKILL_PACKAGE" => "Skill package",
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
            : string.Equals(scenarioId, BlackboxScenarioIds.ExecutorReadOnly, StringComparison.OrdinalIgnoreCase)
                ? (BlackboxRunState.PASSED, "EXECUTOR_V3_ALL_PASSED", "P0-10～P0-11 全部满足正式 Executor 与 Registry 只读契约。")
            : string.Equals(scenarioId, BlackboxScenarioIds.ReleaseContract, StringComparison.OrdinalIgnoreCase)
                ? (BlackboxRunState.PASSED, "RELEASE_V1_ALL_PASSED", "P0-06～P0-09 全部满足 2.0.6 发布契约。")
            : string.Equals(scenarioId, BlackboxScenarioIds.CommandReadOnly, StringComparison.OrdinalIgnoreCase)
                ? (BlackboxRunState.PASSED, "COMMAND_V3_ALL_PASSED", "Executor/Registry 前置和固定只读执行均满足契约。")
                : string.Equals(scenarioId, BlackboxScenarioIds.SseNegative, StringComparison.OrdinalIgnoreCase)
                    ? (BlackboxRunState.PASSED, "SSE_NEGATIVE_ALL_PASSED", "SSE OPTIONS、空请求和非法 JSON 均安全终止。")
                : string.Equals(scenarioId, BlackboxScenarioIds.AiCommandOrchestration, StringComparison.OrdinalIgnoreCase)
                    ? (BlackboxRunState.PASSED, "AI_COMMAND_ORCHESTRATION_ALL_PASSED", "AI 对话成功串行编排两个只读 Command。")
                : string.Equals(scenarioId, BlackboxScenarioIds.RevitCommandSkillPackage, StringComparison.OrdinalIgnoreCase)
                    ? (BlackboxRunState.PASSED, "SKILL_PACKAGE_ALL_PASSED", "Revit 命令开发技能包下载接口满足固定 ZIP 契约。")
                    : (BlackboxRunState.PASSED, "FOUNDATION_V3_ALL_PASSED", "P0-01～P0-05 全部满足正式服务器 Foundation v3 契约。");
    }
}
