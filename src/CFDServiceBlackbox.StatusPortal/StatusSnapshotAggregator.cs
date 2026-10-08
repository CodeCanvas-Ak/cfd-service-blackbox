namespace CFDServiceBlackbox.StatusPortal;

public sealed class StatusSnapshotAggregator(TimeProvider clock)
{
    private const string MonitorOrigin = "MONITOR";
    private const string MonitorProfile = "monitor-suite-v1";
    private const string CurrentSchedule = "automated-suite-v1";
    private static readonly TimeSpan FreshnessGrace = TimeSpan.FromMinutes(30);
    private static readonly HashSet<string> TerminalStates = new(StringComparer.OrdinalIgnoreCase)
    {
        "PASSED", "FAILED", "BLOCKED", "INCONCLUSIVE", "ERROR", "CANCELLED", "INTERRUPTED"
    };
    private static readonly IReadOnlyDictionary<string, string> SafeStepNames = CreateSafeStepNames();
    private static readonly IReadOnlyDictionary<string, string> SafeAssertionNames = CreateSafeAssertionNames();
    private static readonly (string Key, string Name, string CaseId)[] AiModels =
    [
        ("gpt-5.6-sol", "GPT-5.6 Sol", "AI-P021-GPT-5-6-SOL"),
        ("gpt-5.6-terra", "GPT-5.6 Terra", "AI-P021-GPT-5-6-TERRA"),
        ("gpt-5.6-luna", "GPT-5.6 Luna", "AI-P021-GPT-5-6-LUNA"),
        ("gpt-6-astra", "GPT-6 Astra", "AI-P021-GPT-6-ASTRA"),
        ("gpt-6-sol", "GPT-6 Sol", "AI-P021-GPT-6-SOL"),
        ("gpt-6-luna", "GPT-6 Luna", "AI-P021-GPT-6-LUNA"),
        ("gpt-6.1-sol", "GPT-6.1 Sol", "AI-P021-GPT-6-1-SOL"),
        // The public key remains `deepseek-chat` for historical compatibility;
        // the active request model is now deepseek-flash.
        ("deepseek-chat", "DeepSeek V4.1 Flash", "AI-P021-DEEPSEEK")
    ];
    private static readonly IReadOnlyDictionary<string, string> ScenarioStepPrefixes =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["service.blackbox.foundation.v3"] = "F3-",
            ["service.blackbox.release-contract.v1"] = "R1-",
            ["service.blackbox.agent-command-surface.v1"] = "ACS1-",
            ["service.blackbox.executor-readonly.v3"] = "E3-",
            ["service.blackbox.command-concurrency.v1"] = "CC1-",
            ["service.blackbox.ai-command-orchestration.v1"] = "A2-",
            // Historical monitor rounds used the retired v2 id; keep their
            // detail readable while exposing only the merged v1 check.
            ["service.blackbox.ai-command-orchestration.v2"] = "A2-",
            ["service.blackbox.ai-service-connectivity.v1"] = "AI-",
            ["service.blackbox.revit-command-skill-package.v1"] = "R2-"
        };

    public StatusOverview Aggregate(RunnerSourceSnapshot source) => Aggregate(source, clock.GetUtcNow());

    public StatusOverview Aggregate(RunnerSourceSnapshot source, DateTimeOffset now)
    {
        var sourceRuns = source.Runs.ToList();
        if (source.ActiveRun is { } activeSourceRun &&
            sourceRuns.All(run => !RepresentsSameRun(run, activeSourceRun)))
        {
            sourceRuns.Add(activeSourceRun);
        }

        var runs = sourceRuns.Where(IsMonitorRun).ToList();
        if (source.ActiveRun is { } activeRun && IsMonitorRun(activeRun))
        {
            var persistedIndex = runs.FindIndex(run => RepresentsSameRun(run, activeRun));
            if (persistedIndex >= 0)
                runs[persistedIndex] = activeRun;
            else
                runs.Add(activeRun);
        }
        var allRounds = runs
            .GroupBy(run => run.Provenance!.MonitorRequestId!, StringComparer.Ordinal)
            .Select(MonitorRound.Create)
            .OrderByDescending(round => round.SortTime)
            .ToArray();
        var rounds = allRounds.Take(5).ToArray();

        var latest = rounds.FirstOrDefault();
        var latestComplete = allRounds.FirstOrDefault(round => round.IsComplete);
        var latestScheduledRun = sourceRuns
            .Where(IsCurrentScheduledRun)
            .OrderByDescending(item => item.EndedAtUtc ?? item.StartedAtUtc)
            .FirstOrDefault();
        var independentRuns = sourceRuns
            .Where(IsIndependentPublicRun)
            .ToArray();
        var scheduledPlan = BuildScheduledPlan(sourceRuns);
        var sourceDataAtUtc = sourceRuns
            .Where(run => IsMonitorRun(run) || IsCurrentScheduledRun(run) || IsIndependentPublicRun(run))
            .Select(run => run.EndedAtUtc ?? run.StartedAtUtc)
            .MaxOrNull();
        var schedule = source.Schedules.FirstOrDefault(item =>
            string.Equals(item.ScheduleId, CurrentSchedule, StringComparison.Ordinal));
        var validUntil = latestComplete is null
            ? null
            : NextExpectedOccurrence(schedule, latestComplete.CompletedAt)?.Add(FreshnessGrace);
        var environmentReady = source.Status.IsEnvironmentReady && source.Metrics.Ready &&
            string.Equals(source.Metrics.ServiceState, "READY", StringComparison.OrdinalIgnoreCase);
        var evidenceHealthy = source.HistoryWarningCount == 0 && source.Metrics.EvidenceWarningCount == 0 &&
            (latest is null || latest.SelectedRuns.All(run =>
                !IsTerminal(run.State) || IsVerified(run)));

        var state = ResolveOverallState(
            latest,
            environmentReady,
            evidenceHealthy,
            !source.Metrics.ScheduleSuspended,
            validUntil,
            now);
        var authenticatedHistory = (source.AuthenticatedBrowserHistory ?? []).ToList();
        var currentAuthenticatedBrowser = BuildAuthenticatedBrowser(source.AuthenticatedBrowser, now, LatestFullCheckRun(sourceRuns));
        if (currentAuthenticatedBrowser.ObservedAtUtc is { } observedAtUtc &&
            authenticatedHistory.All(entry => entry.ObservedAtUtc != observedAtUtc))
        {
            authenticatedHistory.Add(new RunnerAuthenticatedHistoryEntry
            {
                ObservedAtUtc = observedAtUtc,
                State = AuthenticationHistoryState(currentAuthenticatedBrowser.Result),
                Summary = currentAuthenticatedBrowser.Summary
            });
        }
        var historyRuns = BuildHistoryRuns(allRounds, sourceRuns, authenticatedHistory, now);
        var checkSummaries = PublicCheckCatalog.All
            .Select(definition => BuildCheck(definition, latest, rounds, historyRuns,
                latestScheduledRun,
                sourceRuns,
                state != PublicStatusState.UNKNOWN, now))
            .ToArray();
        if (state == PublicStatusState.UNKNOWN && latestScheduledRun is null && independentRuns.Length == 0)
        {
            var unknownHistory = BuildUnknownHistoryDays(now);
            checkSummaries = checkSummaries
                .Select(check => check with { HistoryDays = unknownHistory })
                .ToArray();
        }
        var recentRounds = rounds.Select(round => new StatusRecentRound(
                round.State,
                round.CompletedAt ?? round.SortTime,
                round.DurationMs,
                round.SelectedRuns.Count,
                PublicCheckCatalog.All.Count))
            .Concat(latestScheduledRun is null
                ? []
                : [new StatusRecentRound(
                    StateFor(latestScheduledRun, null),
                    latestScheduledRun.EndedAtUtc ?? latestScheduledRun.StartedAtUtc,
                    latestScheduledRun.DurationMs,
                    PublicCheckCatalog.All.Count(definition =>
                        StateForScheduled(definition, latestScheduledRun) != PublicStatusState.UNKNOWN),
                    PublicCheckCatalog.All.Count)])
            .Concat(independentRuns
                .Where(run => IsTerminal(run.State))
                .Select(run => new StatusRecentRound(
                    StateFor(run, null),
                    RunTime(run),
                    run.DurationMs,
                    1,
                    1)))
            .OrderByDescending(round => round.CheckedAtUtc)
            .Take(5)
            .ToArray();
        var latestCompleteCheckAtUtc = new DateTimeOffset?[]
            {
                latestComplete?.CompletedAt,
                latestScheduledRun is not null && IsTerminal(latestScheduledRun.State)
                    ? RunTime(latestScheduledRun)
                    : null,
                independentRuns
                    .Where(run => IsTerminal(run.State))
                    .Select(RunTime)
                    .MaxOrNull()
            }
            .Where(value => value.HasValue)
            .Select(value => value!.Value)
            .MaxOrNull();
        var (headline, summary) = PublicCopy.For(state);
        // The day bars count concrete public executions, not component steps
        // from only the newest batch. Exclude the independent SSO rail, which
        // does not contribute to the eight-check service history.
        var historyEntries = historyRuns
            .Where(run => run.Checks.Any(check => check.Key != "sso-authentication"))
            .Select(run => (SortTime: run.EndedAtUtc ?? run.StartedAtUtc ?? now, run.State));
        var hasHistoryEvidence = latestScheduledRun is not null || independentRuns.Length > 0;
        var historyDays = state == PublicStatusState.UNKNOWN && !hasHistoryEvidence
            ? BuildUnknownHistoryDays(now)
            : BuildHistoryDays(historyEntries, now, preferKnownState: hasHistoryEvidence);

        return new StatusOverview(
            state,
            headline,
            summary,
            true,
            now,
            sourceDataAtUtc,
            validUntil,
            latestCompleteCheckAtUtc,
            latestScheduledRun is not null
                ? checkSummaries.Count(check => check.State != PublicStatusState.UNKNOWN)
                : latest?.SelectedRuns.Count ?? 0,
            PublicCheckCatalog.All.Count,
            recentRounds.Count(round => round.State == PublicStatusState.HEALTHY),
            recentRounds.Length,
            environmentReady,
            evidenceHealthy,
            recentRounds,
            checkSummaries)
        {
            HistoryDays = historyDays,
            HistoryRuns = historyRuns,
            AuthenticatedBrowser = currentAuthenticatedBrowser,
            ScheduledPlan = scheduledPlan
        };
    }

    private static bool RepresentsSameRun(RunnerRunSource left, RunnerRunSource right)
    {
        if (!string.IsNullOrWhiteSpace(left.RunId) && !string.IsNullOrWhiteSpace(right.RunId))
            return string.Equals(left.RunId, right.RunId, StringComparison.Ordinal);

        return string.Equals(left.ScenarioId, right.ScenarioId, StringComparison.Ordinal) &&
            string.Equals(
                left.Provenance?.MonitorRequestId,
                right.Provenance?.MonitorRequestId,
                StringComparison.Ordinal) &&
            left.StartedAtUtc == right.StartedAtUtc;
    }

    public StatusOverview SourceUnavailable(StatusOverview? previous, DateTimeOffset now)
    {
        var checks = previous?.Checks.Select(item => item with
        {
            State = PublicStatusState.UNKNOWN,
            Reason = "当前无法读取检查数据，请稍后重试。",
            HistoryDays = BuildUnknownHistoryDays(now),
            Steps =
            [
                new StatusCheckStep("数据连接", PublicStatusState.UNKNOWN, "当前无法读取检查数据。")
            ]
        }).ToArray() ?? PublicCheckCatalog.All.Select(definition => EmptyCheck(definition, "当前无法读取检查数据，请稍后重试。", now)).ToArray();

        return new StatusOverview(
            PublicStatusState.UNKNOWN,
            "状态未知",
            "当前无法读取后台检查数据，请稍后重试。",
            false,
            now,
            previous?.SourceDataAtUtc,
            null,
            previous?.LastCompleteCheckAtUtc,
            previous?.CoveredChecks ?? 0,
            PublicCheckCatalog.All.Count,
            previous?.RecentPassedRounds ?? 0,
            previous?.RecentRoundCount ?? 0,
            false,
            false,
            previous?.RecentRounds ?? [],
            checks)
        {
            HistoryDays = BuildUnknownHistoryDays(now),
            HistoryRuns = [],
            AuthenticatedBrowser = previous?.AuthenticatedBrowser,
            ScheduledPlan = previous?.ScheduledPlan
        };
    }

    private static PublicScheduledPlanStatus BuildScheduledPlan(IReadOnlyList<RunnerRunSource> runs)
    {
        var run = runs
            .Where(IsCurrentScheduledRun)
            .OrderByDescending(item => item.EndedAtUtc ?? item.StartedAtUtc)
            .FirstOrDefault();
        if (run is null)
            return new(PublicStatusState.UNKNOWN, null, false, "尚无可用的定时计划结果。");

        var checkedAt = run.EndedAtUtc ?? run.StartedAtUtc;
        if (run.State is "PENDING" or "RUNNING")
            return new(PublicStatusState.CHECKING, checkedAt, false, "定时计划正在执行。");

        var verified = string.Equals(run.EvidenceIntegrity, "VERIFIED", StringComparison.OrdinalIgnoreCase);
        if (string.Equals(run.State, "PASSED", StringComparison.OrdinalIgnoreCase) && verified)
            return new(PublicStatusState.HEALTHY, checkedAt, true, "运行终态 PASSED，证据 VERIFIED。");

        return new(PublicStatusState.ATTENTION, checkedAt, verified, verified
            ? $"定时计划终态为 {run.State}。"
            : "定时计划已结束，但证据完整性未通过验证。");
    }

    private static bool IsCurrentScheduledRun(RunnerRunSource run) =>
        string.Equals(run.Provenance?.RunOrigin, "SCHEDULED", StringComparison.Ordinal) &&
        string.Equals(run.Provenance?.ScheduleId, CurrentSchedule, StringComparison.Ordinal);

    private static PublicAuthenticatedBrowserStatus BuildAuthenticatedBrowser(
        RunnerAuthenticatedBrowserSource? source,
        DateTimeOffset now,
        RunnerRunSource? latestFullCheckRun = null)
    {
        source ??= new RunnerAuthenticatedBrowserSource
        {
            Result = "Not configured",
            SessionState = "NOT_CHECKED"
        };
        var result = source.Result switch
        {
            "Pass" => "Pass",
            "Fail" => "Fail",
            "Not configured" => "Not configured",
            "Re-authentication required" => "Re-authentication required",
            "Not authorized" => "Not authorized",
            "Deferred by design" => "Deferred by design",
            _ => "Fail"
        };
        var sessionState = source.SessionState switch
        {
            "NOT_CHECKED" => "NOT_CHECKED",
            "AUTHENTICATED" => "AUTHENTICATED",
            "REAUTHENTICATION_REQUIRED" => "REAUTHENTICATION_REQUIRED",
            "NOT_AUTHORIZED" => "NOT_AUTHORIZED",
            "ERROR" => "ERROR",
            _ => "ERROR"
        };
        if (!AuthenticatedBrowserFactsAreConsistent(source, result, sessionState))
        {
            return new PublicAuthenticatedBrowserStatus(
                "Fail",
                source.ObservedAtUtc,
                false,
                false,
                "ERROR",
                new PublicAuthenticatedBrowserSurface(false, false, false, false),
                new PublicAuthenticatedBrowserIdentity(false, false, false),
                new PublicAuthenticatedBrowserAi(false, false, false, false, false, false),
                "认证监测证据",
                "认证浏览器监测未通过或摘要无法验证。");
        }
        var stage = source.FailureStage switch
        {
            null or "" => null,
            "认证监测门禁" => "认证监测门禁",
            "认证监测前置" => "认证监测前置",
            "认证监测授权" => "认证监测授权",
            "认证监测计划" => "认证监测计划",
            "未登录门禁" => "未登录门禁",
            "SSO Session" => "SSO Session",
            "身份状态" => "身份状态",
            "固定文字 AI 前置" => "固定文字 AI 前置",
            "固定文字 AI" => "固定文字 AI",
            "认证监测执行" => "认证监测执行",
            "认证监测证据" => "认证监测证据",
            _ => "认证监测"
        };
        var summary = result switch
        {
            "Pass" => "认证 Session 与固定文字 AI 流程满足脱敏监测合同。",
            "Not configured" => "认证浏览器 Profile 或监测门禁尚未配置。",
            "Re-authentication required" => "当前持久浏览器 Session 需要本人重新认证。",
            "Not authorized" => "本次认证浏览器监测尚未获得授权。",
            "Deferred by design" => "本项按当前验收边界延期执行。",
            _ => "认证浏览器监测未通过或摘要无法验证。"
        };

        // A full suite is the authoritative synchronization point for the
        // public SSO row. The authentication facts still come from the
        // redacted browser summary, but its displayed observation time must
        // follow the same batch timestamp even when a later standalone
        // browser probe has updated the source summary.
        var observedAtUtc = source.ObservedAtUtc is not null && latestFullCheckRun is not null
            ? RunTime(latestFullCheckRun)
            : source.ObservedAtUtc;

        return new PublicAuthenticatedBrowserStatus(
            result,
            observedAtUtc,
            source.TargetAccessed,
            source.ProfileConfigured,
            sessionState,
            new PublicAuthenticatedBrowserSurface(
                source.Surface.UnauthenticatedGateChecked,
                source.Surface.UnauthenticatedGatePassed,
                source.Surface.AuthenticatedFloatingChecked,
                source.Surface.AuthenticatedFloatingVisible),
            new PublicAuthenticatedBrowserIdentity(
                source.Identity.Authenticated,
                source.Identity.AccountPresent,
                source.Identity.DevicePresent),
            new PublicAuthenticatedBrowserAi(
                source.Ai.RequestSent,
                source.Ai.SseStarted,
                source.Ai.TerminalReceived,
                source.Ai.ToolCallDetected,
                source.Ai.ProviderOrKeyInputRequired,
                source.Ai.ConversationRestored),
            stage,
            summary)
        {
            SessionVerification = source.SessionVerification is { } verification &&
                (source.ObservedAtUtc is null || verification.ObservedAtUtc >= source.ObservedAtUtc)
                ? new PublicSessionVerification(
                    verification.ObservedAtUtc,
                    now - verification.ObservedAtUtc >= TimeSpan.Zero && now - verification.ObservedAtUtc <= TimeSpan.FromSeconds(90)
                        ? verification.State switch
                        {
                            "HEALTHY" => PublicStatusState.HEALTHY,
                            "ATTENTION" => PublicStatusState.ATTENTION,
                            _ => PublicStatusState.UNKNOWN
                        }
                        : PublicStatusState.UNKNOWN)
                : null
        };
    }

    private static RunnerRunSource? LatestFullCheckRun(IReadOnlyList<RunnerRunSource> runs) =>
        runs
            .Where(run => IsFullCheckSuite(run) && IsTerminal(run.State))
            .OrderByDescending(RunTime)
            .FirstOrDefault();

    private static string AuthenticationHistoryState(string result) => result switch
    {
        "Pass" => "HEALTHY",
        "Fail" or "Re-authentication required" => "ATTENTION",
        _ => "UNKNOWN"
    };

    private static bool IsFullCheckSuite(RunnerRunSource run) =>
        string.Equals(run.ScenarioId, "service.blackbox.full-check-suite.v1", StringComparison.Ordinal);

    private static bool AuthenticatedBrowserFactsAreConsistent(
        RunnerAuthenticatedBrowserSource source,
        string result,
        string sessionState)
    {
        var identity = source.Identity;
        var ai = source.Ai;
        var surface = source.Surface;
        if ((!source.ProfileConfigured && source.TargetAccessed) ||
            (surface.UnauthenticatedGatePassed && !surface.UnauthenticatedGateChecked) ||
            (surface.AuthenticatedFloatingVisible && !surface.AuthenticatedFloatingChecked) ||
            (surface.AuthenticatedFloatingChecked && !identity.Authenticated) ||
            identity.Authenticated != (sessionState == "AUTHENTICATED") ||
            ((identity.AccountPresent || identity.DevicePresent) && !identity.Authenticated) ||
            ((ai.SseStarted || ai.TerminalReceived || ai.ToolCallDetected || ai.ConversationRestored) && !ai.RequestSent) ||
            (ai.ConversationRestored && (!ai.TerminalReceived || ai.ToolCallDetected)))
            return false;

        return result switch
        {
            "Pass" => source.TargetAccessed && source.ProfileConfigured && identity.Authenticated &&
                identity.AccountPresent && identity.DevicePresent && surface.AuthenticatedFloatingChecked &&
                ai.RequestSent && ai.SseStarted &&
                ai.TerminalReceived && !ai.ToolCallDetected && !ai.ProviderOrKeyInputRequired && ai.ConversationRestored,
            "Not configured" => !source.TargetAccessed && !source.ProfileConfigured &&
                sessionState == "NOT_CHECKED" && !ai.RequestSent,
            "Re-authentication required" => source.TargetAccessed && source.ProfileConfigured &&
                sessionState == "REAUTHENTICATION_REQUIRED" && !identity.Authenticated,
            "Not authorized" => !source.TargetAccessed && !source.ProfileConfigured &&
                sessionState == "NOT_AUTHORIZED" && !ai.RequestSent,
            "Deferred by design" => !source.TargetAccessed && !source.ProfileConfigured &&
                sessionState == "NOT_CHECKED" && !ai.RequestSent,
            "Fail" => true,
            _ => false
        };
    }

    private static PublicStatusState ResolveOverallState(
        MonitorRound? latest,
        bool environmentReady,
        bool evidenceHealthy,
        bool scheduleHealthy,
        DateTimeOffset? validUntil,
        DateTimeOffset now)
    {
        if (!environmentReady || !evidenceHealthy || !scheduleHealthy || latest?.HasKnownFailure == true)
            return PublicStatusState.ATTENTION;
        if (latest?.HasRunning == true)
            return PublicStatusState.CHECKING;
        if (latest is null || !latest.IsComplete || validUntil is null || validUntil <= now)
            return PublicStatusState.UNKNOWN;
        return latest.State;
    }

    private static StatusCheckSummary BuildCheck(
        PublicCheckDefinition definition,
        MonitorRound? latest,
        IReadOnlyList<MonitorRound> rounds,
        IReadOnlyList<StatusHistoryRun> historyRuns,
        RunnerRunSource? scheduledRun,
        IReadOnlyList<RunnerRunSource> sourceRuns,
        bool preferKnownHistory,
        DateTimeOffset now)
    {
        var monitorRun = latest?.RunFor(definition.ScenarioId);
        var directRun = sourceRuns
            .Where(run => IsUsableIndependentRun(definition, run))
            .OrderByDescending(run => run.EndedAtUtc ?? run.StartedAtUtc)
            .FirstOrDefault();
        var latestBatchRun = sourceRuns
            .Where(run => IsAcceptanceSuite(run) &&
                (IsRunForDefinition(definition, run) ||
                 (IsFullCheckSuite(run) && (run.State is "PENDING" or "RUNNING"))))
            .OrderByDescending(RunTime)
            .FirstOrDefault();
        var effectiveScheduledRun = scheduledRun is not null &&
            (StateForScheduled(definition, scheduledRun) != PublicStatusState.UNKNOWN ||
             FollowsLatestScheduledBatch(definition))
                ? scheduledRun
                : LatestUsableScheduledRun(definition, sourceRuns, scheduledRun);
        var latestRun = new[]
            {
                monitorRun,
                directRun,
                latestBatchRun,
                effectiveScheduledRun
            }
            .Where(run => run is not null)
            .OrderByDescending(run => RunTime(run!))
            .FirstOrDefault();
        var useScheduled = latestRun is not null && IsCurrentScheduledRun(latestRun);
        var useMonitor = monitorRun is not null && ReferenceEquals(latestRun, monitorRun);
        var useBatch = latestRun is not null && IsAcceptanceSuite(latestRun);
        var batchState = useBatch ? StateForAcceptanceSuite(definition, latestRun) : PublicStatusState.UNKNOWN;
        var batchWasNotExecuted = useBatch && batchState == PublicStatusState.UNKNOWN &&
            IsTerminal(latestRun!.State);
        var state = useBatch
            ? batchWasNotExecuted ? PublicStatusState.ATTENTION : batchState
            : latestRun is not null ? StateFor(latestRun, useMonitor ? latest : null)
                : StateFor(null, latest);
        state = NormalizeCheckState(definition, state);
        var selectedRound = useMonitor || latestRun is null ? latest : null;
        var reason = batchWasNotExecuted
            ? useScheduled ? "本轮定时批次未执行到本项，需要关注。" : "本次一键测试未执行到本项，需要关注。"
            : useBatch
                ? ReasonForAcceptanceSuite(state)
            : ReasonFor(latestRun, selectedRound);
        var sourceKind = useScheduled
            ? "SCHEDULED_BATCH"
            : useMonitor
                ? "MONITOR_ROUND"
                : useBatch
                    ? "MANUAL_BATCH"
                    : latestRun is not null && IsIndependentPublicRun(latestRun)
                        ? "INDEPENDENT_CHECK"
                        : "NONE";
        var recentStates = rounds
            .Select(round => (round.SortTime, State: NormalizeCheckState(definition, StateFor(round.RunFor(definition.ScenarioId), round))))
            .Concat(scheduledRun is not null && StateForScheduled(definition, scheduledRun) != PublicStatusState.UNKNOWN
                ? [(RunTime(scheduledRun), StateForScheduled(definition, scheduledRun))]
                : [])
            .Concat(sourceRuns
                .Where(run => IsIndependentPublicRun(run) && IsRunForDefinition(definition, run))
                .Select(run => (RunTime(run), State: NormalizeCheckState(definition, StateForPublic(definition, run, null)))))
            .OrderByDescending(item => item.Item1)
            .Take(5)
            .Select(item => item.State)
            .ToList();
        var effectiveRun = latestRun;
        var steps = BuildSafeSteps(definition, effectiveRun, selectedRound);
        var durationMs = DurationFor(definition, effectiveRun, selectedRound);
        var historyEntries = historyRuns
            .Select(run => (SortTime: run.EndedAtUtc ?? run.StartedAtUtc,
                Check: run.Checks.FirstOrDefault(check => check.Key == definition.Key)))
            .Where(item => item.SortTime.HasValue && item.Check is not null)
            .Select(item => (SortTime: item.SortTime!.Value, State: item.Check!.State));

        return new StatusCheckSummary(
            definition.Key,
            definition.BusinessName,
            state,
            effectiveRun?.EndedAtUtc ?? effectiveRun?.StartedAtUtc,
            durationMs,
            reason,
            sourceKind,
            recentStates,
            steps)
        {
            HistoryDays = BuildHistoryDays(historyEntries, now, preferKnownState: preferKnownHistory),
            Models = definition.Key == "ai-service-connectivity" ? BuildAiModels(effectiveRun) : null
        };
    }

    private static PublicStatusState NormalizeCheckState(PublicCheckDefinition definition, PublicStatusState state) => state;

    private static StatusCheckSummary EmptyCheck(PublicCheckDefinition definition, string reason, DateTimeOffset now) => new(
        definition.Key,
        definition.BusinessName,
        PublicStatusState.UNKNOWN,
        null,
        null,
        reason,
        "NONE",
        [],
        [new StatusCheckStep("检查结果", PublicStatusState.UNKNOWN, reason)])
    {
        HistoryDays = BuildUnknownHistoryDays(now),
        Models = definition.Key == "ai-service-connectivity" ? BuildAiModels(null) : null
    };

    private static IReadOnlyList<StatusAiModelState> BuildAiModels(RunnerRunSource? run) =>
        AiModels.Select(model =>
        {
            var matching = run?.Steps.Where(step =>
                string.Equals(step.CaseId?.Trim(), model.CaseId, StringComparison.OrdinalIgnoreCase)).ToArray();
            var state = PublicStatusState.UNKNOWN;
            if (run is not null && IsTerminal(run.State) && matching is { Length: 1 } &&
                !IsPreviousResultUnknown(matching[0]))
            {
                state = StateForStep(matching[0].State);
                if (state == PublicStatusState.HEALTHY && !IsVerified(run))
                    state = PublicStatusState.ATTENTION;
            }
            else if (matching is { Length: > 1 } && run is not null && IsTerminal(run.State))
            {
                state = PublicStatusState.ATTENTION;
            }
            return new StatusAiModelState(model.Key, model.Name, state);
        }).ToArray();

    private static IReadOnlyList<StatusCheckStep> BuildSafeSteps(
        PublicCheckDefinition definition,
        RunnerRunSource? run,
        MonitorRound? round)
    {
        if (run is null)
        {
            var missingState = NormalizeCheckState(definition, StateFor(run, round));
            return [new StatusCheckStep("检查结果", missingState,
                missingState == PublicStatusState.UNKNOWN && string.Equals(definition.Key, "ai-service-connectivity", StringComparison.Ordinal)
                    ? "结果尚未形成明确终态。" : ReasonFor(run, round))];
        }

        var resultState = StateForPublic(definition, run, round);
        var aiConnectivity = string.Equals(run.ScenarioId, "service.blackbox.ai-service-connectivity.v1", StringComparison.Ordinal);
        var evidenceState = !IsTerminal(run.State)
            ? aiConnectivity ? PublicStatusState.UNKNOWN : PublicStatusState.CHECKING
            : IsVerified(run) ? PublicStatusState.HEALTHY : PublicStatusState.ATTENTION;
        var safeSteps = new List<StatusCheckStep>();
        var seenCaseIds = new HashSet<string>(StringComparer.Ordinal);
        var aiModels = definition.Key == "ai-service-connectivity" ? BuildAiModels(run) : null;
        foreach (var step in run.Steps)
        {
            var caseId = step.CaseId?.Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(caseId) || !seenCaseIds.Add(caseId) ||
                !IsStepForDefinition(definition, run, caseId) ||
                !TryGetSafeStepName(caseId, out var businessName))
                continue;
            var stepState = StateForStep(step.State);
            var modelIndex = Array.FindIndex(AiModels, model => model.CaseId == caseId);
            if (modelIndex >= 0 && aiModels is not null)
                stepState = aiModels[modelIndex].State;
            if (aiConnectivity && (step.State is "PENDING" or "RUNNING"))
                stepState = PublicStatusState.UNKNOWN;
            if (definition.Key == "ai-service-connectivity" && step.State == "BLOCKED" &&
                step.ObservedCode?.StartsWith("PREVIOUS_", StringComparison.Ordinal) == true)
                stepState = PublicStatusState.UNKNOWN;
            var publicStep = new StatusCheckStep(
                businessName,
                stepState,
                SafeStepReason(step))
            {
                Assertions = BuildSafeAssertions(step, run)
            };
            safeSteps.Add(publicStep);
        }

        if (safeSteps.Count == 0)
            safeSteps.AddRange(BuildFallbackSteps(definition, run, resultState));
        safeSteps.Add(new StatusCheckStep(
            "证据校验",
            evidenceState,
            !IsTerminal(run.State)
                ? "检查结束后再校验证据。"
                : IsVerified(run) ? "检查记录完整，可供追溯。" : "检查记录未通过完整性校验。"));
        return safeSteps;
    }

    private static long? DurationFor(PublicCheckDefinition definition, RunnerRunSource? run, MonitorRound? round)
    {
        var source = run ?? round?.RunFor(definition.ScenarioId);
        if (source is null) return null;

        // A scheduled/full acceptance run contains several public checks in
        // one run_id. Use only the matching case durations so each card shows
        // its own measured time instead of repeating the batch total.
        if (IsAcceptanceSuite(source))
        {
            var durations = source.Steps
                .Where(step => !string.IsNullOrWhiteSpace(step.CaseId) && AcceptanceSuiteCaseBelongsTo(definition, step.CaseId!, source.ScenarioId))
                .Where(step => !IsPreviousResultUnknown(step))
                .Select(step => step.DurationMs)
                .ToArray();
            return durations.Length > 0 && durations.All(value => value.HasValue)
                ? durations.Sum(value => value!.Value)
                : null;
        }

        return source.DurationMs;
    }

    private static bool IsStepForDefinition(PublicCheckDefinition definition, RunnerRunSource run, string caseId) =>
        IsStepForScenario(run.ScenarioId, caseId) ||
        // Acceptance-suite runs are persisted as a single batch (manual or
        // scheduled) and expose the component cases in their step list. Map
        // those cases to the corresponding public check so a completed batch
        // is reflected consistently across all cards.
        (IsAcceptanceSuite(run) && AcceptanceSuiteCaseBelongsTo(definition, caseId, run.ScenarioId));

    private static bool AcceptanceSuiteCaseBelongsTo(PublicCheckDefinition definition, string caseId, string? scenarioId = null) => definition.Key switch
    {
        "service-entry" => caseId.StartsWith("F3-", StringComparison.Ordinal),
        "install-update" => caseId.StartsWith("R1-", StringComparison.Ordinal),
        "agent-command" => caseId is "F3-P003-AGENT-STATE" or "F3-P004-PING" or "F3-P004-UNKNOWN-ACTION",
        "executor" => caseId.StartsWith("E3-", StringComparison.Ordinal),
        // The public "操作结果彼此独立" card is the parallel-command rail.
        // Full-check batches execute its CC1 block; historical acceptance
        // batches still project their C3 single-command contract here.
        "command-isolation" => string.Equals(scenarioId, "service.blackbox.full-check-suite.v1", StringComparison.Ordinal)
            ? caseId.StartsWith("CC1-", StringComparison.Ordinal)
            : caseId.StartsWith("C3-", StringComparison.Ordinal),
        "ai-session" => caseId.StartsWith("A2-", StringComparison.Ordinal),
        "ai-service-connectivity" => caseId.StartsWith("AI-", StringComparison.Ordinal),
        "skill-package" => caseId.StartsWith("R2-", StringComparison.Ordinal),
        _ => false
    };

    private static PublicStatusState StateForScheduled(PublicCheckDefinition definition, RunnerRunSource? run)
    {
        if (run is null) return PublicStatusState.UNKNOWN;
        var isActive = run.State is "PENDING" or "RUNNING";
        var steps = run.Steps
            .Where(step => !string.IsNullOrWhiteSpace(step.CaseId) && AcceptanceSuiteCaseBelongsTo(definition, step.CaseId!, run.ScenarioId))
            .ToArray();
        if (steps.Length == 0) return isActive ? PublicStatusState.CHECKING : PublicStatusState.UNKNOWN;

        // A full-check suite is fail-closed and stops after the first
        // inconclusive stage. Later component steps are persisted as
        // BLOCKED/PREVIOUS_RESULT_UNKNOWN, which means this component was
        // not exercised; it must not overwrite a recent independent result
        // or appear as a component failure in the public portal.
        var exercisedSteps = steps
            .Where(step => !IsPreviousResultUnknown(step))
            .ToArray();
        if (exercisedSteps.Length == 0) return isActive ? PublicStatusState.CHECKING : PublicStatusState.UNKNOWN;

        if (isActive && IsFullCheckSuite(run) && !FullCheckComponentHasStarted(definition, run, steps))
            return PublicStatusState.CHECKING;

        var states = exercisedSteps
            .Select(step => StateForStep(step.State))
            .ToArray();
        if (states.Contains(PublicStatusState.ATTENTION)) return PublicStatusState.ATTENTION;
        if (states.Contains(PublicStatusState.CHECKING) || (isActive && states.Contains(PublicStatusState.UNKNOWN)))
            return PublicStatusState.CHECKING;
        if (states.Contains(PublicStatusState.UNKNOWN)) return PublicStatusState.ATTENTION;
        // A batch can fail in a later, unrelated component after this
        // component has already completed successfully. Project the
        // component's own steps here; otherwise the overview card disagrees
        // with its detail dialog and turns healthy AI/skill checks yellow
        // merely because AI orchestration failed afterwards.
        return states.All(state => state == PublicStatusState.HEALTHY)
            && (isActive || string.Equals(run.EvidenceIntegrity, "VERIFIED", StringComparison.OrdinalIgnoreCase))
            ? PublicStatusState.HEALTHY
            : PublicStatusState.ATTENTION;
    }

    private static bool FullCheckComponentHasStarted(
        PublicCheckDefinition definition,
        RunnerRunSource run,
        IReadOnlyList<RunnerStepSource> steps)
    {
        var expectedCaseIds = run.CaseIds is not null
            ? run.CaseIds.Where(caseId => !string.IsNullOrWhiteSpace(caseId) &&
                AcceptanceSuiteCaseBelongsTo(definition, caseId, run.ScenarioId))
            : definition.Key switch
        {
            "service-entry" => SafeStepNames.Keys.Where(caseId =>
                caseId.StartsWith("F3-P001-", StringComparison.Ordinal) ||
                caseId.StartsWith("F3-P002-", StringComparison.Ordinal) ||
                caseId == "F3-P005-JSON-404"),
            "install-update" => SafeStepNames.Keys.Where(caseId => caseId.StartsWith("R1-", StringComparison.Ordinal)),
            "agent-command" => SafeStepNames.Keys.Where(caseId =>
                caseId is "F3-P003-AGENT-STATE" or "F3-P004-PING" or "F3-P004-UNKNOWN-ACTION"),
            "executor" => SafeStepNames.Keys.Where(caseId => caseId.StartsWith("E3-", StringComparison.Ordinal)),
            "command-isolation" => ["CC1-PRE-STATUS", "CC1-PRE-REGISTRY", "CC1-FIRST", "CC1-SECOND"],
            "ai-session" => ["A2-P016-ORCHESTRATION"],
            // Keep retired AI-P021-CONNECTIVITY evidence readable in
            // historical runs, but do not require that legacy case before
            // the current fixed model set is considered started.
            "ai-service-connectivity" => AiModels.Select(model => model.CaseId),
            "skill-package" => SafeStepNames.Keys.Where(caseId => caseId.StartsWith("R2-", StringComparison.Ordinal)),
            _ => []
        };

        var expected = expectedCaseIds.ToHashSet(StringComparer.Ordinal);
        return expected.Count > 0 && expected.All(caseId =>
            steps.Any(step => string.Equals(step.CaseId, caseId, StringComparison.Ordinal)));
    }

    private static PublicStatusState HistoryStateForScheduled(PublicCheckDefinition definition, RunnerRunSource run)
    {
        var state = StateForScheduled(definition, run);
        return state == PublicStatusState.UNKNOWN && FollowsLatestScheduledBatch(definition)
            ? PublicStatusState.ATTENTION
            : state;
    }

    private static RunnerRunSource? LatestUsableScheduledRun(
        PublicCheckDefinition definition,
        IReadOnlyList<RunnerRunSource> sourceRuns,
        RunnerRunSource? latestScheduledRun)
    {
        if (latestScheduledRun is not null && StateForScheduled(definition, latestScheduledRun) != PublicStatusState.UNKNOWN)
            return latestScheduledRun;
        return sourceRuns
            .Where(IsCurrentScheduledRun)
            .OrderByDescending(RunTime)
            .FirstOrDefault(run => StateForScheduled(definition, run) != PublicStatusState.UNKNOWN);
    }

    private static bool IsPreviousResultUnknown(RunnerStepSource step) =>
        string.Equals(step.State?.Trim(), "BLOCKED", StringComparison.OrdinalIgnoreCase) &&
        (step.ObservedCode?.Trim().StartsWith("PREVIOUS_", StringComparison.OrdinalIgnoreCase) == true);

    private static PublicStatusState StateForAcceptanceSuite(PublicCheckDefinition definition, RunnerRunSource? run) =>
        run is not null && IsAcceptanceSuite(run) ? StateForScheduled(definition, run) : PublicStatusState.UNKNOWN;

    private static PublicStatusState StateForPublic(
        PublicCheckDefinition definition,
        RunnerRunSource? run,
        MonitorRound? round) =>
        run is not null && IsAcceptanceSuite(run)
            ? StateForAcceptanceSuite(definition, run)
            : StateFor(run, round);

    private static string ReasonForAcceptanceSuite(PublicStatusState state) => state switch
    {
        PublicStatusState.HEALTHY => "验收批次中本项检查已通过，且证据已验证。",
        PublicStatusState.CHECKING => "验收批次正在执行本项检查。",
        PublicStatusState.ATTENTION => "验收批次中的本项检查需要关注。",
        _ => "最近验收批次未包含本项可公开映射的结果。"
    };

    private static bool IsStepForScenario(string scenarioId, string caseId)
    {
        if (ScenarioStepPrefixes.TryGetValue(scenarioId, out var prefix) &&
            caseId.StartsWith(prefix, StringComparison.Ordinal))
            return true;
        return string.Equals(scenarioId, "service.blackbox.ai-command-orchestration.v1", StringComparison.Ordinal) &&
               caseId.StartsWith("A1-", StringComparison.Ordinal);
    }

    private static PublicStatusState StateForStep(string? state) => state?.Trim().ToUpperInvariant() switch
    {
        "PASSED" => PublicStatusState.HEALTHY,
        "PENDING" or "RUNNING" => PublicStatusState.CHECKING,
        "FAILED" or "BLOCKED" or "INCONCLUSIVE" or "ERROR" or "CANCELLED" or "INTERRUPTED" => PublicStatusState.ATTENTION,
        _ => PublicStatusState.UNKNOWN
    };

    private static string SafeStepReason(RunnerStepSource step)
    {
        var code = step.ObservedCode?.Trim().ToUpperInvariant();
        if (step.HttpStatus == 503)
            return "AI 上游暂不可用（HTTP 503），本轮未形成模型结果。";
        if (string.Equals(code, "AI_RESPONSES_HTTP_INVALID", StringComparison.Ordinal))
            return "AI 上游未返回可用的 Responses 结果，本轮未形成模型结果。";

        return step.State?.Trim().ToUpperInvariant() switch
        {
            "PASSED" => "未发现问题。",
            "PENDING" => "等待检查。",
            "RUNNING" => "正在检查。",
            "BLOCKED" => "当前条件不足，本项尚未完成。",
            "INCONCLUSIVE" => "结果待维护人员确认。",
            "CANCELLED" => "检查已停止。",
            "INTERRUPTED" => "检查意外中断，需要维护人员复核。",
            "FAILED" or "ERROR" => "本项需要维护人员在后台查看详情。",
            _ => "结果状态暂未确认。"
        };
    }

    private static IReadOnlyList<StatusCheckStep> BuildFallbackSteps(
        PublicCheckDefinition definition,
        RunnerRunSource run,
        PublicStatusState resultState)
    {
        if (resultState != PublicStatusState.ATTENTION)
            return [new StatusCheckStep("检查结果", resultState, ResultExplanation(run))];

        var code = (run.ErrorCode ?? run.ObservedCode ?? string.Empty).Trim().ToUpperInvariant();
        var isRunnerException = code is "BLACKBOX_RUNNER_EXCEPTION" or "RUNNER_EXCEPTION";
        var isAi = string.Equals(definition.Key, "ai-session", StringComparison.Ordinal);
        var stage = isAi ? "AI 编排启动" : "检查执行";
        var explanation = isRunnerException
            ? isAi
                ? "黑盒执行器在 AI 编排启动阶段发生异常，本次未访问目标服务，因此没有生成后续编排断言。"
                : "黑盒执行器自身发生异常，本次未进入可公开检查步骤。"
            : !run.TargetAccessed
                ? "检查在访问目标服务前终止，未生成后续步骤。"
                : "本项检查未通过，具体原因已在后台运行记录中受控记录。";
        return [new StatusCheckStep(stage, PublicStatusState.ATTENTION, explanation)];
    }

    private static IReadOnlyList<StatusCheckAssertion> BuildSafeAssertions(RunnerStepSource step, RunnerRunSource run)
    {
        return step.Assertions
            .Where(item => !string.IsNullOrWhiteSpace(item.Name))
            .Select(item => item.Name!.Trim().ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .Where(SafeAssertionNames.ContainsKey)
            .Select(name =>
            {
                var source = step.Assertions.First(item => string.Equals(item.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase));
                var assertionState = !IsTerminal(run.State)
                    ? PublicStatusState.CHECKING
                    : source.Passed ? PublicStatusState.HEALTHY : PublicStatusState.ATTENTION;
                return new StatusCheckAssertion(
                    SafeAssertionNames[name],
                    assertionState,
                    !IsTerminal(run.State)
                        ? "检查结束后再确认此断言。"
                        : source.Passed ? "断言满足。" : "断言未满足，需要维护人员复核。");
            })
            .ToArray();
    }

    private static IReadOnlyList<StatusHistoryDay> BuildHistoryDays(
        IEnumerable<(DateTimeOffset SortTime, PublicStatusState State)> entries,
        DateTimeOffset now,
        bool preferKnownState = false)
    {
        var timeZone = ResolveChinaTimeZone();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, timeZone).DateTime);
        var start = today.AddDays(-13);
        var grouped = entries
            .Select(item => (Date: DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(item.SortTime, timeZone).DateTime), item.State))
            .Where(item => item.Date >= start && item.Date <= today)
            .GroupBy(item => item.Date)
            .ToDictionary(group => group.Key, group => BuildHistoryDay(group.Key, group.Select(item => item.State), preferKnownState), EqualityComparer<DateOnly>.Default);
        return Enumerable.Range(0, 14)
            .Select(offset => grouped.TryGetValue(start.AddDays(offset), out var day)
                ? day
                : UnknownHistoryDay(start.AddDays(offset)))
            .ToArray();
    }

    private static IReadOnlyList<StatusHistoryRun> BuildHistoryRuns(
        IReadOnlyList<MonitorRound> monitorRounds,
        IReadOnlyList<RunnerRunSource> sourceRuns,
        IReadOnlyList<RunnerAuthenticatedHistoryEntry> authenticatedHistory,
        DateTimeOffset now)
    {
        var timeZone = ResolveChinaTimeZone();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, timeZone).DateTime);
        var start = today.AddDays(-13);
        var entries = new List<(DateTimeOffset SortTime, StatusHistoryRun Run)>();

        foreach (var round in monitorRounds)
        {
            var checks = PublicCheckCatalog.All
                .Select(definition =>
                {
                    var run = round.RunFor(definition.ScenarioId);
                    var state = NormalizeCheckState(
                        definition,
                        run is null ? StateFor(null, round) : StateFor(run, round));
                    return new StatusHistoryRunCheck(definition.Key, definition.BusinessName, state)
                    {
                        Models = definition.Key == "ai-service-connectivity" ? BuildAiModels(run) : null
                    };
                })
                .ToArray();
            var started = round.SelectedRuns
                .Select(run => (DateTimeOffset?)run.StartedAtUtc)
                .OrderBy(value => value)
                .FirstOrDefault();
            var ended = round.SelectedRuns
                .Select(run => run.EndedAtUtc)
                .Where(value => value.HasValue)
                .OrderByDescending(value => value)
                .FirstOrDefault();
            AddHistoryRun(entries, round.SortTime, start, today, new StatusHistoryRun(
                started,
                ended,
                HistoryStateForRound(round),
                checks));
        }

        // Scheduled batches and independent/manual checks do not participate
        // in MonitorRound grouping, so retain each concrete execution as its
        // own timestamped entry.  Only public, mapped checks are projected.
        foreach (var run in sourceRuns.Where(item => IsCurrentScheduledRun(item) || IsIndependentPublicRun(item)))
        {
            var checks = PublicCheckCatalog.All
                .Where(definition => IsAcceptanceSuite(run)
                    ? HistoryStateForScheduled(definition, run) != PublicStatusState.UNKNOWN
                    : IsRunForDefinition(definition, run))
                .Select(definition =>
                {
                    var state = IsAcceptanceSuite(run)
                        ? HistoryStateForScheduled(definition, run)
                        : NormalizeCheckState(definition, StateForPublic(definition, run, null));
                    return new StatusHistoryRunCheck(definition.Key, definition.BusinessName, state)
                    {
                        Models = definition.Key == "ai-service-connectivity" ? BuildAiModels(run) : null
                    };
                })
                .ToList();
            if (checks.Count == 0) continue;
            // A batch may fail outside the cases mapped to the eight public
            // checks. Keep that failure visible without blaming a healthy
            // component or turning the entire execution green.
            if (StateFor(run, null) == PublicStatusState.ATTENTION &&
                checks.All(check => check.State != PublicStatusState.ATTENTION))
                checks.Add(new StatusHistoryRunCheck("batch-result", "本次运行结果", PublicStatusState.ATTENTION));
            AddHistoryRun(entries, RunTime(run), start, today, new StatusHistoryRun(
                run.StartedAtUtc,
                run.EndedAtUtc,
                ReduceHistoryStates(checks.Select(check => check.State).ToArray(), preferKnownState: true),
                checks));
        }

        var matchedAuthenticationObservations = new HashSet<DateTimeOffset>();
        foreach (var scheduledRun in sourceRuns.Where(IsCurrentScheduledRun))
        {
            var runTime = RunTime(scheduledRun);
            var observation = authenticatedHistory
                .Where(entry => Math.Abs((entry.ObservedAtUtc - runTime).TotalMinutes) <= 10)
                .OrderBy(entry => Math.Abs((entry.ObservedAtUtc - runTime).Ticks))
                .FirstOrDefault();
            if (observation is null) continue;

            var state = observation.State switch
            {
                "HEALTHY" => PublicStatusState.HEALTHY,
                "ATTENTION" => PublicStatusState.ATTENTION,
                "CHECKING" => PublicStatusState.CHECKING,
                _ => PublicStatusState.UNKNOWN
            };
            matchedAuthenticationObservations.Add(observation.ObservedAtUtc);
            AddHistoryRun(entries, observation.ObservedAtUtc, start, today, new StatusHistoryRun(
                observation.ObservedAtUtc,
                observation.ObservedAtUtc,
                state,
                [new StatusHistoryRunCheck("sso-authentication", "SSO 登录认证", state)]));
        }

        foreach (var entry in authenticatedHistory.Where(entry => !matchedAuthenticationObservations.Contains(entry.ObservedAtUtc)))
        {
            var state = entry.State switch
            {
                "HEALTHY" => PublicStatusState.HEALTHY,
                "ATTENTION" => PublicStatusState.ATTENTION,
                "CHECKING" => PublicStatusState.CHECKING,
                _ => PublicStatusState.UNKNOWN
            };
            AddHistoryRun(entries, entry.ObservedAtUtc, start, today, new StatusHistoryRun(
                entry.ObservedAtUtc,
                entry.ObservedAtUtc,
                state,
                [new StatusHistoryRunCheck("sso-authentication", "SSO 登录认证", state)]));
        }

        return entries
            .OrderByDescending(item => item.SortTime)
            .Select(item => item.Run)
            .ToArray();
    }

    private static void AddHistoryRun(
        ICollection<(DateTimeOffset SortTime, StatusHistoryRun Run)> entries,
        DateTimeOffset sortTime,
        DateOnly start,
        DateOnly today,
        StatusHistoryRun run)
    {
        var timeZone = ResolveChinaTimeZone();
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(sortTime, timeZone).DateTime);
        if (date >= start && date <= today)
            entries.Add((sortTime, run));
    }

    private static StatusHistoryDay BuildHistoryDay(DateOnly date, IEnumerable<PublicStatusState> states, bool preferKnownState = false)
    {
        var values = states.ToArray();
        var healthy = values.Count(state => state == PublicStatusState.HEALTHY);
        var attention = values.Count(state => state == PublicStatusState.ATTENTION);
        var checking = values.Count(state => state == PublicStatusState.CHECKING);
        var unknown = values.Count(state => state == PublicStatusState.UNKNOWN);
        var state = ReduceHistoryStates(values, preferKnownState);
        return new StatusHistoryDay(date.ToString("yyyy-MM-dd"), state, values.Length, healthy, attention, checking, unknown);
    }

    private static PublicStatusState HistoryStateForRound(MonitorRound round) =>
        ReduceHistoryStates(PublicCheckCatalog.All.Select(definition =>
            NormalizeCheckState(definition, StateFor(round.RunFor(definition.ScenarioId), round))).ToArray(), preferKnownState: true);

    private static PublicStatusState ReduceHistoryStates(
        IReadOnlyCollection<PublicStatusState> states,
        bool preferKnownState)
    {
        if (states.Contains(PublicStatusState.ATTENTION)) return PublicStatusState.ATTENTION;
        if (states.Contains(PublicStatusState.CHECKING)) return PublicStatusState.CHECKING;
        if (preferKnownState && states.Contains(PublicStatusState.UNKNOWN) && states.Contains(PublicStatusState.HEALTHY))
            return PublicStatusState.ATTENTION;
        if (states.Contains(PublicStatusState.HEALTHY)) return PublicStatusState.HEALTHY;
        return PublicStatusState.UNKNOWN;
    }

    private static StatusHistoryDay UnknownHistoryDay(DateOnly date) =>
        new(date.ToString("yyyy-MM-dd"), PublicStatusState.UNKNOWN, 0, 0, 0, 0, 0);

    private static IReadOnlyList<StatusHistoryDay> BuildUnknownHistoryDays(DateTimeOffset now)
    {
        var timeZone = ResolveChinaTimeZone();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, timeZone).DateTime);
        return Enumerable.Range(0, 14).Select(offset => UnknownHistoryDay(today.AddDays(offset - 13))).ToArray();
    }

    private static string ResultExplanation(RunnerRunSource run) => run.State.ToUpperInvariant() switch
    {
        "PASSED" => "本项检查未发现异常。",
        "PENDING" or "RUNNING" => "本项正在检查。",
        _ => "本项需要维护人员在后台查看详情。"
    };

    private static PublicStatusState StateFor(RunnerRunSource? run, MonitorRound? round)
    {
        if (run is null)
            return round?.HasRunning == true ? PublicStatusState.CHECKING : PublicStatusState.UNKNOWN;
        if (run.State is "PENDING" or "RUNNING")
            return string.Equals(run.ScenarioId, "service.blackbox.ai-service-connectivity.v1", StringComparison.Ordinal)
                ? PublicStatusState.UNKNOWN
                : PublicStatusState.CHECKING;
        if (string.Equals(run.State, "PASSED", StringComparison.OrdinalIgnoreCase) && IsVerified(run))
            return PublicStatusState.HEALTHY;
        return PublicStatusState.ATTENTION;
    }

    private static string ReasonFor(RunnerRunSource? run, MonitorRound? round)
    {
        if (run is null)
            return round?.HasKnownFailure == true
                ? "前序检查需要关注，本轮未继续执行。"
                : round?.HasRunning == true
                    ? "本轮尚未执行到此项。"
                    : "本轮没有可用结果。";
        if (run.State is "PENDING" or "RUNNING") return "正在执行固定自动检查。";
        if (string.Equals(run.State, "PASSED", StringComparison.OrdinalIgnoreCase) && !IsVerified(run))
            return "检查已结束，但证据完整性未通过验证。";
        if (string.Equals(run.State, "PASSED", StringComparison.OrdinalIgnoreCase))
            return "最近一次检查未发现异常。";
        return "最近一次检查需要关注，请联系维护人员查看后台详情。";
    }

    private static bool IsMonitorRun(RunnerRunSource run) =>
        PublicCheckCatalog.All.Any(item => string.Equals(item.ScenarioId, run.ScenarioId, StringComparison.Ordinal)) &&
        string.Equals(run.Provenance?.RunOrigin, MonitorOrigin, StringComparison.Ordinal) &&
        string.Equals(run.Provenance?.MonitorProfileId, MonitorProfile, StringComparison.Ordinal) &&
        IsValidMonitorRequestId(run.Provenance?.MonitorRequestId);

    private static bool IsIndependentPublicRun(RunnerRunSource run) =>
        string.Equals(run.Provenance?.RunOrigin, "MANUAL", StringComparison.Ordinal) &&
        PublicCheckCatalog.All.Any(definition => IsRunForDefinition(definition, run));

    private static bool IsUsableIndependentRun(PublicCheckDefinition definition, RunnerRunSource run) =>
        IsIndependentPublicRun(run) && IsRunForDefinition(definition, run) &&
        (!IsAcceptanceSuite(run) || StateForScheduled(definition, run) != PublicStatusState.UNKNOWN);

    private static bool IsRunForDefinition(PublicCheckDefinition definition, RunnerRunSource run) =>
        string.Equals(definition.ScenarioId, run.ScenarioId, StringComparison.Ordinal) ||
        (string.Equals(definition.ScenarioId, "service.blackbox.ai-command-orchestration.v1", StringComparison.Ordinal) &&
         string.Equals(run.ScenarioId, "service.blackbox.ai-command-orchestration.v2", StringComparison.Ordinal)) ||
        (IsAcceptanceSuite(run) && run.Steps.Any(step =>
            !string.IsNullOrWhiteSpace(step.CaseId) &&
            AcceptanceSuiteCaseBelongsTo(definition, step.CaseId!, run.ScenarioId)));

    private static bool FollowsLatestScheduledBatch(PublicCheckDefinition definition) =>
        definition.Key is "ai-session" or "skill-package";

    private static bool IsAcceptanceSuite(RunnerRunSource run) =>
        string.Equals(run.ScenarioId, "service.blackbox.acceptance-suite.v1", StringComparison.Ordinal) ||
        string.Equals(run.ScenarioId, "service.blackbox.acceptance-suite.v2", StringComparison.Ordinal) ||
        string.Equals(run.ScenarioId, "service.blackbox.full-check-suite.v1", StringComparison.Ordinal);

    private static DateTimeOffset RunTime(RunnerRunSource run) => run.EndedAtUtc ?? run.StartedAtUtc;

    private static bool IsValidMonitorRequestId(string? value) =>
        value is { Length: 36 } &&
        value.StartsWith("mon_", StringComparison.Ordinal) &&
        value.AsSpan(4).ToArray().All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static bool IsTerminal(string state) => TerminalStates.Contains(state);

    private static bool IsVerified(RunnerRunSource run) =>
        string.Equals(run.EvidenceIntegrity, "VERIFIED", StringComparison.OrdinalIgnoreCase);

    private static DateTimeOffset? NextExpectedOccurrence(RunnerScheduleSource? schedule, DateTimeOffset? after)
    {
        if (schedule is null || after is null || schedule.Legacy || schedule.ReadOnly ||
            !string.Equals(schedule.TimeZone, "Asia/Shanghai", StringComparison.Ordinal) ||
            schedule.State is not ("READY" or "AUTHORIZATION_EXPIRING" or "RUNNING" or "DISABLED"))
            return null;
        if (!TimeOnly.TryParse(schedule.TimeLocal, out var scheduledTime)) return null;
        var timeZone = ResolveChinaTimeZone();
        var localAfter = TimeZoneInfo.ConvertTime(after.Value, timeZone);

        if (string.Equals(schedule.Cadence, "DAILY", StringComparison.Ordinal) ||
            string.Equals(schedule.Cadence, "WEEKDAYS", StringComparison.Ordinal))
        {
            for (var dayOffset = 0; dayOffset <= 8; dayOffset++)
            {
                var date = DateOnly.FromDateTime(localAfter.Date).AddDays(dayOffset);
                if (string.Equals(schedule.Cadence, "WEEKDAYS", StringComparison.Ordinal) && IsWeekend(date.DayOfWeek))
                    continue;
                var candidate = ToUtc(date, scheduledTime, timeZone);
                if (candidate > after.Value) return candidate;
            }
            return null;
        }

        var allDayHourly = string.Equals(schedule.Cadence, "HOURLY", StringComparison.Ordinal);
        if (!allDayHourly && !string.Equals(schedule.Cadence, "HOURLY_WEEKDAYS", StringComparison.Ordinal)) return null;
        if (allDayHourly)
        {
            var minuteAnchor = new TimeOnly(0, scheduledTime.Minute);
            for (var dayOffset = 0; dayOffset <= 8; dayOffset++)
            {
                var date = DateOnly.FromDateTime(localAfter.Date).AddDays(dayOffset);
                for (var candidateTime = minuteAnchor; candidateTime <= new TimeOnly(23, minuteAnchor.Minute); candidateTime = candidateTime.AddHours(1))
                {
                    var candidate = ToUtc(date, candidateTime, timeZone);
                    if (candidate > after.Value) return candidate;
                    if (candidateTime.Hour == 23) break;
                }
            }
            return null;
        }
        if (!TimeOnly.TryParse(schedule.WindowStartLocal, out var windowStart) ||
            !TimeOnly.TryParse(schedule.WindowEndLocal, out var windowEnd) || windowStart > windowEnd)
            return null;
        var first = new TimeOnly(windowStart.Hour, scheduledTime.Minute);
        if (first < windowStart) first = first.AddHours(1);
        for (var dayOffset = 0; dayOffset <= 8; dayOffset++)
        {
            var date = DateOnly.FromDateTime(localAfter.Date).AddDays(dayOffset);
            if (IsWeekend(date.DayOfWeek)) continue;
            for (var candidateTime = first; candidateTime <= windowEnd; candidateTime = candidateTime.AddHours(1))
            {
                var candidate = ToUtc(date, candidateTime, timeZone);
                if (candidate > after.Value) return candidate;
            }
        }
        return null;
    }

    private static bool IsWeekend(DayOfWeek day) => day is DayOfWeek.Saturday or DayOfWeek.Sunday;

    private static DateTimeOffset ToUtc(DateOnly date, TimeOnly time, TimeZoneInfo timeZone)
    {
        var unspecified = DateTime.SpecifyKind(date.ToDateTime(time), DateTimeKind.Unspecified);
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(unspecified, timeZone));
    }

    private static TimeZoneInfo ResolveChinaTimeZone()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Asia/Shanghai"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.FindSystemTimeZoneById("China Standard Time"); }
    }

    private static bool TryGetSafeStepName(string caseId, out string businessName)
    {
        if (SafeStepNames.TryGetValue(caseId, out businessName!)) return true;
        var releaseCaseId = caseId;
        var methodGuard = caseId.StartsWith("R1-P008-", StringComparison.Ordinal);
        if (methodGuard)
        {
            var separator = caseId.LastIndexOf('-');
            if (caseId[(separator + 1)..] is not ("HEAD" or "POST" or "PUT" or "PATCH" or "DELETE" or "OPTIONS"))
                return false;
            releaseCaseId = $"R1-{caseId[8..separator]}";
        }

        businessName = releaseCaseId switch
        {
            "R1-AUTOCAD-SETUP" => "AutoCAD 正式安装包下载",
            "R1-AUTOCAD-UPDATE" => "AutoCAD 更新包下载",
            "R1-HISTORY-AUTOCAD-1-0-6-SETUP" => "AutoCAD 历史安装包保持不变",
            "R1-AUTOCAD-LEGACY-1-0-3" or "R1-AUTOCAD-LEGACY-1-0-5" => "AutoCAD 旧下载链接指向当前安装包",
            "R1-AUTOCAD-CHECK-UPGRADE" when !methodGuard => "AutoCAD 旧版更新可用",
            "R1-AUTOCAD-CHECK-CURRENT" when !methodGuard => "AutoCAD 当前版本无需更新",
            "R1-AUTOCAD-CHECK-NO-DOWNGRADE" when !methodGuard => "AutoCAD 不进行版本降级",
            _ => string.Empty
        };
        if (businessName.Length == 0 && releaseCaseId.StartsWith("R1-HISTORY-REVIT-2-0-", StringComparison.Ordinal))
        {
            var versionAndKind = releaseCaseId[21..];
            var separator = versionAndKind.IndexOf('-');
            if (separator > 0 && int.TryParse(versionAndKind[..separator], out var version) && version is >= 6 and <= 11)
                businessName = versionAndKind[(separator + 1)..] switch
                {
                    "SETUP" => "Revit 历史安装包保持不变",
                    "UPDATE" => "Revit 历史更新包保持不变",
                    _ => string.Empty
                };
        }
        if (methodGuard && businessName.Length > 0)
            businessName = $"{businessName}：仅允许下载";
        return businessName.Length > 0;
    }

    private static IReadOnlyDictionary<string, string> CreateSafeStepNames()
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["F3-P001-SHORT-ENTRY"] = "产品入口一致性",
            ["F3-P001-LANDING"] = "正式入口访问",
            ["F3-P001-FLOATING"] = "客户端页面访问",
            ["F3-P002-LIVE"] = "服务在线状态",
            ["F3-P002-READY"] = "服务就绪状态",
            ["F3-P003-AGENT-STATE"] = "运行服务状态",
            ["F3-P004-PING"] = "基础通信",
            ["F3-P004-UNKNOWN-ACTION"] = "未知操作处理",
            ["F3-P005-JSON-404"] = "未知地址处理",
            ["R1-P006-COMPAT-PAGE"] = "兼容下载页面",
            ["R1-P006-SETUP-CANONICAL"] = "正式安装包下载",
            ["R1-P006-SETUP-COMPAT"] = "兼容安装包下载",
            ["R1-P007-UPDATE-ZIP"] = "更新包下载",
            ["R1-P008-OLD-VERSION-404"] = "旧版安装包拒绝",
            ["R1-P008-OLD-UPDATE-404"] = "旧版更新包拒绝",
            ["R1-P008-FUTURE-SETUP-404"] = "未来版本安装包拒绝",
            ["R1-P008-FUTURE-VERSION-404"] = "未来版本更新包拒绝",
            ["R1-P008-STATIC-BYPASS-404"] = "非公开下载路径拒绝",
            ["R1-P008-OTHER-FILE-404"] = "错误安装包文件名拒绝",
            ["R1-P008-OTHER-UPDATE-FILE-404"] = "错误更新包文件名拒绝",
            ["R1-P009-UPGRADE"] = "可用更新检查",
            ["R1-P009-CURRENT"] = "当前版本检查",
            ["R1-P009-NO-DOWNGRADE"] = "版本降级保护",
            ["R1-P009-UNKNOWN-CHANNEL"] = "未知更新通道处理",
            ["R1-P009-UNSUPPORTED-SOFTWARE"] = "AutoCAD 更新信息隔离",
            ["ACS1-INVALID-JSON"] = "异常请求处理",
            ["ACS1-COMMAND-LIST"] = "可用命令读取",
            ["ACS1-COMMAND-SCHEMA"] = "命令参数说明读取",
            ["ACS1-COMPAT-PAGE-POST"] = "兼容下载页面写入拒绝",
            ["ACS1-COMPAT-OTHER-FILE-404"] = "兼容下载文件名拒绝",
            ["E3-P010-STATUS"] = "Revit 客户端状态",
            ["E3-P011-REGISTRY"] = "Revit 可用功能列表",
            ["CC1-PRE-STATUS"] = "运行前客户端状态",
            ["CC1-PRE-REGISTRY"] = "运行前命令能力",
            ["CC1-FIRST"] = "第一项只读操作",
            ["CC1-SECOND"] = "第二项只读操作",
            ["A2-P017-CONVERSATIONS-BEFORE"] = "运行前会话记录",
            ["A2-P016-ORCHESTRATION"] = "AI 只读命令编排",
            ["A2-P017-CONVERSATIONS-AFTER"] = "新会话绑定",
            ["A2-P018-MESSAGES"] = "会话消息确认",
            ["AI-P021-CONNECTIVITY"] = "AI 服务连通性 · GPT-5.5",
            ["AI-P021-GPT-5-6-SOL"] = "AI 服务连通性 · GPT-5.6 Sol",
            ["AI-P021-GPT-5-6-TERRA"] = "AI 服务连通性 · GPT-5.6 Terra",
            ["AI-P021-GPT-5-6-LUNA"] = "AI 服务连通性 · GPT-5.6 Luna",
            ["AI-P021-GPT-6-ASTRA"] = "AI 服务连通性 · GPT-6 Astra",
            ["AI-P021-GPT-6-SOL"] = "AI 服务连通性 · GPT-6 Sol",
            ["AI-P021-GPT-6-LUNA"] = "AI 服务连通性 · GPT-6 Luna",
            ["AI-P021-GPT-6-1-SOL"] = "AI 服务连通性 · GPT-6.1 Sol",
            ["AI-P021-DEEPSEEK"] = "AI 服务连通性 · DeepSeek V4.1 Flash",
            ["A1-P016-ORCHESTRATION"] = "AI 只读命令编排",
            ["A1-P017-CONVERSATIONS"] = "会话列表读取",
            ["A1-P018-MESSAGES"] = "会话消息确认",
            ["R2-P020-SKILL-PACKAGE"] = "技能包下载"
        };

        var releaseResources = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["SETUP"] = "正式安装包",
            ["COMPAT-SETUP"] = "兼容安装包",
            ["UPDATE"] = "更新包"
        };
        var methodActions = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["HEAD"] = "读取文件信息",
            ["POST"] = "提交内容",
            ["PUT"] = "替换内容",
            ["PATCH"] = "修改内容",
            ["DELETE"] = "删除内容",
            ["OPTIONS"] = "请求预检"
        };
        foreach (var resource in releaseResources)
            foreach (var method in methodActions)
                names[$"R1-P008-{resource.Key}-{method.Key}"] = $"{resource.Value}不接受{method.Value}";

        foreach (var method in methodActions.Keys)
            names[$"R2-P020-METHOD-{method}"] = "技能包额外访问方式拒绝";
        foreach (var method in new[] { "GET", "HEAD", "POST", "PUT", "PATCH", "DELETE", "OPTIONS" })
            names[$"R2-P020-LEGACY-{method}"] = "旧技能包入口拒绝";
        return names;
    }

    private static IReadOnlyDictionary<string, string> CreateSafeAssertionNames() =>
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["http_200"] = "HTTP 成功响应",
            ["http_status_200"] = "HTTP 成功响应",
            ["http_201"] = "HTTP 创建响应",
            ["http_204"] = "HTTP 空响应",
            ["http_400"] = "请求被安全拒绝",
            ["http_404"] = "未找到响应",
            ["http_405"] = "方法被安全拒绝",
            ["http_503"] = "服务不可用响应",
            ["json_object"] = "JSON 对象格式",
            ["json_payload"] = "JSON 数据格式",
            ["content_type_expected"] = "响应类型正确",
            ["content_type_json"] = "JSON 响应类型正确",
            ["content_type_html"] = "页面类型正确",
            ["content_type_zip"] = "压缩包类型正确",
            ["content_type_sse"] = "事件流类型正确",
            ["status_ok"] = "状态字段正确",
            ["status_completed"] = "检查完成状态",
            ["ok_true"] = "成功标记正确",
            ["sensitive_fields_empty"] = "敏感字段未泄露",
            ["executor_online"] = "Executor 在线",
            ["executor_version_expected"] = "Executor 版本（历史证据）",
            ["executor_current_version_present"] = "当前 Executor 版本已说明",
            ["revit_version_expected"] = "Revit 版本符合预期",
            ["fixed_readonly_command_online"] = "只读命令在线",
            ["fixed_readonly_command_registered"] = "只读命令已登记",
            ["fixed_readonly_command_non_destructive"] = "只读命令无破坏性",
            ["fixed_readonly_command_listed"] = "只读命令已列出",
            ["user_message_present"] = "用户消息已记录",
            ["assistant_message_present"] = "助手消息已记录",
            ["terminal_event"] = "终态事件已记录",
            ["request_id_present"] = "请求标识已记录",
            ["response_id_present"] = "响应标识已返回",
            ["model_gpt_5_2"] = "模型路由为 gpt-5.2",
            ["model_expected"] = "模型路由符合预期",
            ["output_present"] = "响应输出已返回",
            ["output_message_present"] = "助手消息输出已返回",
            ["response_status_completed"] = "Responses 已完成",
            ["retry_absent"] = "未发生自动重试",
            ["zip_readable"] = "压缩包可读取",
            ["zip_entries_safe"] = "压缩包内容安全",
            ["active_agents_non_negative_integer"] = "Agent 数量有效",
            ["ai_plan_allowed"] = "AI 计划符合允许范围",
            ["allow_get_only"] = "仅允许读取操作",
            ["approved_command_order"] = "命令顺序符合登记",
            ["approved_second_command_present"] = "第二项命令符合登记",
            ["artifact_marker_valid"] = "制品标记有效",
            ["assistant_text_present"] = "助手文本已记录",
            ["body_non_empty"] = "响应内容非空",
            ["body_not_truncated"] = "响应内容完整",
            ["cache_control_immutable"] = "缓存策略安全",
            ["channel_production"] = "发布通道正确",
            ["command_available"] = "命令可用",
            ["commands_array_non_empty"] = "命令列表非空",
            ["commands_have_id_and_name"] = "命令信息完整",
            ["commands_version_positive"] = "命令版本有效",
            ["components_ready"] = "组件状态就绪",
            ["content_array_non_empty"] = "内容列表非空",
            ["content_disposition_attachment"] = "下载响应头正确",
            ["content_length_match"] = "内容长度匹配",
            ["content_type_executable"] = "执行文件类型正确",
            ["controlled_http_400"] = "错误请求已受控",
            ["controlled_sse_400"] = "事件流错误已受控",
            ["controlled_sse_error"] = "事件流异常已受控",
            ["error_sanitized"] = "错误信息已脱敏",
            ["error_expected"] = "错误结果符合预期",
            ["error_page_heuristic_clear"] = "错误页面无敏感信息",
            ["exactly_two_command_run_calls"] = "命令调用次数正确",
            ["fixed_readonly_output_schema_fields"] = "只读输出结构正确",
            ["http_200_or_400"] = "HTTP 响应符合预期",
            ["identity_match"] = "身份信息匹配",
            ["input_schema_object"] = "输入参数结构正确",
            ["invalid_json_error"] = "非法 JSON 已受控",
            // Keep both labels readable: 2.0.11 belongs to archived runs,
            // while 2.0.12 is the active release contract.
            ["latest_version_2_0_11"] = "最新版本为 2.0.11（历史证据）",
            ["latest_version_2_0_12"] = "最新版本为 2.0.12",
            ["no_store"] = "禁止缓存",
            ["noindex"] = "禁止索引",
            ["object_object_absent"] = "响应对象结构正确",
            ["online_descriptors_complete"] = "在线信息完整",
            ["output_schema_object"] = "输出参数结构正确",
            ["package_url_canonical"] = "安装包地址规范",
            ["referrer_policy_no_referrer"] = "来源策略安全",
            ["registry_output_schema_available"] = "注册表输出结构可用",
            ["release_sha256_match"] = "发布摘要匹配",
            ["release_size_match"] = "发布大小匹配",
            ["response_non_empty"] = "响应非空",
            ["response_size_non_zero"] = "响应大小有效",
            ["result_content_non_empty"] = "结果内容非空",
            ["result_structured_object"] = "结果结构化对象正确",
            ["runtime_status_present"] = "运行状态已返回",
            ["runtime_status_running"] = "运行状态正确",
            ["setup_filename_present"] = "安装包文件名正确",
            ["sha256_match"] = "文件摘要匹配",
            ["software_revit"] = "软件类型为 Revit",
            ["update_available_expected"] = "更新可用性符合预期",
            ["validation_error"] = "校验错误已受控",
            ["wait_true"] = "等待状态正确",
            ["x_content_type_options_nosniff"] = "内容类型防嗅探",
            ["x_robots_tag_noindex"] = "搜索索引已禁止",
            ["zip_contains_command_template"] = "压缩包包含命令模板",
            ["zip_contains_readme"] = "压缩包包含说明文档"
        };

    private sealed class MonitorRound
    {
        private readonly IReadOnlyDictionary<string, RunnerRunSource> _runsByScenario;

        private MonitorRound(IReadOnlyDictionary<string, RunnerRunSource> runsByScenario, bool hasDuplicate)
        {
            _runsByScenario = runsByScenario;
            HasDuplicate = hasDuplicate;
            SelectedRuns = runsByScenario.Values.ToArray();
            SortTime = SelectedRuns.Select(run => run.EndedAtUtc ?? run.StartedAtUtc).Max();
            IsComplete = SelectedRuns.Count == PublicCheckCatalog.All.Count && SelectedRuns.All(run => IsTerminal(run.State));
            CompletedAt = IsComplete ? SelectedRuns.Max(run => run.EndedAtUtc) : null;
            HasRunning = SelectedRuns.Any(run => run.State is "PENDING" or "RUNNING");
            HasKnownFailure = HasDuplicate || SelectedRuns.Any(run =>
                IsTerminal(run.State) &&
                (!string.Equals(run.State, "PASSED", StringComparison.OrdinalIgnoreCase) || !IsVerified(run)));
            DurationMs = IsComplete && SelectedRuns.All(run => run.DurationMs.HasValue)
                ? SelectedRuns.Sum(run => run.DurationMs!.Value)
                : null;
            State = HasKnownFailure
                ? PublicStatusState.ATTENTION
                : HasRunning
                    ? PublicStatusState.CHECKING
                    : IsComplete ? PublicStatusState.HEALTHY : PublicStatusState.UNKNOWN;
        }

        public IReadOnlyList<RunnerRunSource> SelectedRuns { get; }
        public DateTimeOffset SortTime { get; }
        public DateTimeOffset? CompletedAt { get; }
        public bool IsComplete { get; }
        public bool HasDuplicate { get; }
        public bool HasRunning { get; }
        public bool HasKnownFailure { get; }
        public long? DurationMs { get; }
        public PublicStatusState State { get; }
        public RunnerRunSource? RunFor(string scenarioId)
        {
            if (_runsByScenario.TryGetValue(scenarioId, out var run))
                return run;
            if (string.Equals(scenarioId, "service.blackbox.ai-command-orchestration.v1", StringComparison.Ordinal) &&
                _runsByScenario.TryGetValue("service.blackbox.ai-command-orchestration.v2", out var legacy))
                return legacy;
            return null;
        }

        public static MonitorRound Create(IGrouping<string, RunnerRunSource> group)
        {
            var grouped = group.GroupBy(run => run.ScenarioId, StringComparer.Ordinal).ToArray();
            var selected = grouped.ToDictionary(
                scenario => scenario.Key,
                scenario => scenario.OrderByDescending(run => run.EndedAtUtc ?? run.StartedAtUtc).First(),
                StringComparer.Ordinal);
            return new MonitorRound(selected, grouped.Any(scenario => scenario.Count() != 1));
        }
    }
}

internal static class PublicCopy
{
    public static (string Headline, string Summary) For(PublicStatusState state) => state switch
    {
        PublicStatusState.HEALTHY => ("最近检查未发现异常", "八项固定检查均已完成，记录完整且仍在有效期内。"),
        PublicStatusState.CHECKING => ("正在检查", "新一轮固定检查正在执行，当前未发现明确异常。"),
        PublicStatusState.ATTENTION => ("需要关注", "运行条件、检查结果或证据记录中存在需要维护人员复核的项目。"),
        _ => ("状态未知", "当前没有足够、可信且仍在有效期内的数据用于判断系统状态。")
    };
}

internal static class DateTimeSequenceExtensions
{
    public static DateTimeOffset? MaxOrNull(this IEnumerable<DateTimeOffset> source)
    {
        using var enumerator = source.GetEnumerator();
        if (!enumerator.MoveNext()) return null;
        var maximum = enumerator.Current;
        while (enumerator.MoveNext())
            if (enumerator.Current > maximum) maximum = enumerator.Current;
        return maximum;
    }
}
