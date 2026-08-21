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
        if (!string.Equals(run.ScenarioId, BlackboxScenarioIds.Foundation, StringComparison.OrdinalIgnoreCase))
            return await BlockAsync(run, "SCENARIO_NOT_SUPPORTED", "当前黑盒执行器未登记该场景。", cancellationToken).ConfigureAwait(false);

        if (!_options.HasFoundationAccess)
        {
            var code = _options.FoundationBlockedReason ?? "FOUNDATION_NOT_READY";
            var message = "黑盒目标访问门禁未满足；本轮未访问目标服务。";
            foreach (var item in BlackboxCaseCatalog.FoundationCases)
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

        var outcomes = new List<BlackboxValidationResult>();
        foreach (var item in BlackboxCaseCatalog.FoundationCases)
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

        var final = Summarize(outcomes);
        return new BlackboxExecutionOutcome(final.State, final.Code, final.Message, final.State == BlackboxRunState.ERROR ? final.Code : null);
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
        IReadOnlyList<BlackboxValidationResult> outcomes)
    {
        if (outcomes.Any(item => item.State == BlackboxRunState.ERROR))
            return (BlackboxRunState.ERROR, "FOUNDATION_RUNNER_ERROR", "黑盒执行器自身发生错误。");
        if (outcomes.Any(item => item.State == BlackboxRunState.INCONCLUSIVE))
            return (BlackboxRunState.INCONCLUSIVE, "FOUNDATION_RESULT_INCONCLUSIVE", "至少一个 P0 用例未形成明确终态，未执行自动重试。");
        if (outcomes.Any(item => item.State == BlackboxRunState.FAILED))
            return (BlackboxRunState.FAILED, "FOUNDATION_CONTRACT_FAILED", "至少一个 P0 用例返回了不符合清单的结果。");
        if (outcomes.Any(item => item.State == BlackboxRunState.BLOCKED))
            return (BlackboxRunState.BLOCKED, "FOUNDATION_BLOCKED", "至少一个 P0 用例被安全门阻断。");
        return (BlackboxRunState.PASSED, "FOUNDATION_ALL_PASSED", "P0-01～P0-08 全部满足当前黑盒契约。");
    }
}
