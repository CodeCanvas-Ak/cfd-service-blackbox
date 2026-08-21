using CFDServiceBlackbox.Configuration;
using CFDServiceBlackbox.Models;
using CFDServiceBlackbox.Security;
using CFDServiceBlackbox.Storage;
using CFDServiceBlackbox.Transport;
using System.Diagnostics;

namespace CFDServiceBlackbox.Execution;

public sealed class BlackboxScenarioExecutor
{
    private readonly BlackboxOptions _options;
    private readonly IBlackboxEvidenceStore _evidence;
    private readonly IBlackboxTransport _transport;

    public BlackboxScenarioExecutor(
        BlackboxOptions options,
        IBlackboxEvidenceStore evidence,
        IBlackboxTransport transport)
    {
        _options = options;
        _evidence = evidence;
        _transport = transport;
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

        var disabledCase = cases.FirstOrDefault(item => item.IsAllowed is not null && !item.IsAllowed(_options));
        if (disabledCase is not null)
        {
            var code = disabledCase.BlockedCode ?? "P1_CASE_NOT_ENABLED";
            var message = disabledCase.BlockedMessage ?? "该只读检查未启用；本轮未访问目标服务。";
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
        foreach (var item in cases)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var request = item.BuildRequest(_options);
            var stopwatch = Stopwatch.StartNew();
            var response = await _transport.SendAsync(request, cancellationToken).ConfigureAwait(false);
            stopwatch.Stop();
            run.TargetAccessed = true;
            var validation = BlackboxResponseValidator.Validate(item.CaseId, response, _options.ExpectedStableVersion);
            outcomes.Add(validation);
            await AddStepAsync(run, item, validation, response, stopwatch.ElapsedMilliseconds, cancellationToken).ConfigureAwait(false);
        }

        var final = Summarize(outcomes, run.ScenarioId);
        return new BlackboxExecutionOutcome(final.State, final.Code, final.Message, final.State == BlackboxRunState.ERROR ? final.Code : null);
    }

    private static IReadOnlyList<BlackboxCase>? ResolveCases(string scenarioId) =>
        scenarioId.ToLowerInvariant() switch
        {
            var id when id == BlackboxScenarioIds.Foundation => BlackboxCaseCatalog.FoundationCases,
            var id when id == BlackboxScenarioIds.ReadOnly => BlackboxCaseCatalog.ReadOnlyCases,
            var id when id == BlackboxScenarioIds.ExecutorReadOnly => BlackboxCaseCatalog.ExecutorReadOnlyCases,
            var id when id == BlackboxScenarioIds.CommandE2E => BlackboxCaseCatalog.CommandE2ECases,
            var id when id == BlackboxScenarioIds.AiReadOnly => BlackboxCaseCatalog.AiCases,
            var id when id == BlackboxScenarioIds.ConversationReadOnly => BlackboxCaseCatalog.ConversationCases,
            var id when id == BlackboxScenarioIds.BrowserReadOnly => BlackboxCaseCatalog.BrowserCases,
            _ => null
        };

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
    }

    private static (BlackboxRunState State, string Code, string Message) Summarize(
        IReadOnlyList<BlackboxValidationResult> outcomes,
        string scenarioId)
    {
        var prefix = string.Equals(scenarioId, BlackboxScenarioIds.ReadOnly, StringComparison.OrdinalIgnoreCase)
            ? "P1"
            : string.Equals(scenarioId, BlackboxScenarioIds.ExecutorReadOnly, StringComparison.OrdinalIgnoreCase)
                ? "P0 Executor"
                : string.Equals(scenarioId, BlackboxScenarioIds.CommandE2E, StringComparison.OrdinalIgnoreCase)
                ? "P0 Command"
                : string.Equals(scenarioId, BlackboxScenarioIds.AiReadOnly, StringComparison.OrdinalIgnoreCase)
                    ? "P0 AI"
                    : string.Equals(scenarioId, BlackboxScenarioIds.ConversationReadOnly, StringComparison.OrdinalIgnoreCase)
                        ? "P0 Conversation"
                        : string.Equals(scenarioId, BlackboxScenarioIds.BrowserReadOnly, StringComparison.OrdinalIgnoreCase)
                            ? "P0 Browser"
                : "Foundation";
        if (outcomes.Any(item => item.State == BlackboxRunState.ERROR))
            return (BlackboxRunState.ERROR, $"{prefix.ToUpperInvariant()}_RUNNER_ERROR", "黑盒执行器自身发生错误。");
        if (outcomes.Any(item => item.State == BlackboxRunState.INCONCLUSIVE))
            return (BlackboxRunState.INCONCLUSIVE, $"{prefix.ToUpperInvariant()}_RESULT_INCONCLUSIVE", $"至少一个 {prefix} 用例未形成明确终态，未执行自动重试。");
        if (outcomes.Any(item => item.State == BlackboxRunState.FAILED))
            return (BlackboxRunState.FAILED, $"{prefix.ToUpperInvariant()}_CONTRACT_FAILED", $"至少一个 {prefix} 用例返回了不符合清单的结果。");
        if (outcomes.Any(item => item.State == BlackboxRunState.BLOCKED))
            return (BlackboxRunState.BLOCKED, $"{prefix.ToUpperInvariant()}_BLOCKED", $"至少一个 {prefix} 用例被安全门阻断。");
        return string.Equals(scenarioId, BlackboxScenarioIds.ReadOnly, StringComparison.OrdinalIgnoreCase)
            ? (BlackboxRunState.PASSED, "P1_READONLY_ALL_PASSED", "P1-01～P1-05 全部满足当前只读黑盒契约。")
            : string.Equals(scenarioId, BlackboxScenarioIds.ExecutorReadOnly, StringComparison.OrdinalIgnoreCase)
                ? (BlackboxRunState.PASSED, "P0_EXECUTOR_READONLY_ALL_PASSED", "P0-09～P0-10 全部满足 Executor 与 Command Registry 只读前置契约。")
            : string.Equals(scenarioId, BlackboxScenarioIds.CommandE2E, StringComparison.OrdinalIgnoreCase)
                ? (BlackboxRunState.PASSED, "P0_COMMAND_E2E_PASSED", "P0-09～P0-11 前置和固定只读 Command 均满足契约。")
            : string.Equals(scenarioId, BlackboxScenarioIds.AiReadOnly, StringComparison.OrdinalIgnoreCase)
                ? (BlackboxRunState.PASSED, "P0_AI_READONLY_PASSED", "P0-12 AI SSE 链路满足固定事件契约。")
            : string.Equals(scenarioId, BlackboxScenarioIds.ConversationReadOnly, StringComparison.OrdinalIgnoreCase)
                ? (BlackboxRunState.PASSED, "P0_CONVERSATION_READONLY_PASSED", "P0-13 固定测试会话查询满足只读契约。")
            : string.Equals(scenarioId, BlackboxScenarioIds.BrowserReadOnly, StringComparison.OrdinalIgnoreCase)
                ? (BlackboxRunState.PASSED, "P0_BROWSER_READONLY_PASSED", "P0-14 Floating 入口响应满足页面契约。")
            : (BlackboxRunState.PASSED, "FOUNDATION_ALL_PASSED", "P0-01～P0-08 全部满足当前黑盒契约。");
    }
}
