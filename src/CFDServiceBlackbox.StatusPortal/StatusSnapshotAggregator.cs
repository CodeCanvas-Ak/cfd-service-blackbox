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
    private static readonly IReadOnlyDictionary<string, string> ScenarioStepPrefixes =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["service.blackbox.foundation.v3"] = "F3-",
            ["service.blackbox.release-contract.v1"] = "R1-",
            ["service.blackbox.agent-command-surface.v1"] = "ACS1-",
            ["service.blackbox.executor-readonly.v3"] = "E3-",
            ["service.blackbox.command-concurrency.v1"] = "CC1-",
            ["service.blackbox.ai-command-orchestration.v2"] = "A2-",
            ["service.blackbox.revit-command-skill-package.v1"] = "R2-"
        };

    public StatusOverview Aggregate(RunnerSourceSnapshot source) => Aggregate(source, clock.GetUtcNow());

    public StatusOverview Aggregate(RunnerSourceSnapshot source, DateTimeOffset now)
    {
        var runs = source.Runs.Where(IsMonitorRun).ToList();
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
        var checkSummaries = PublicCheckCatalog.All
            .Select(definition => BuildCheck(definition, latest, rounds))
            .ToArray();
        var recentRounds = rounds.Select(round => new StatusRecentRound(
            round.State,
            round.CompletedAt ?? round.SortTime,
            round.DurationMs,
            round.SelectedRuns.Count,
            PublicCheckCatalog.All.Count)).ToArray();
        var (headline, summary) = PublicCopy.For(state);

        return new StatusOverview(
            state,
            headline,
            summary,
            true,
            now,
            runs.Select(run => run.EndedAtUtc ?? run.StartedAtUtc).MaxOrNull(),
            validUntil,
            latestComplete?.CompletedAt,
            latest?.SelectedRuns.Count ?? 0,
            PublicCheckCatalog.All.Count,
            rounds.Count(round => round.State == PublicStatusState.HEALTHY),
            rounds.Length,
            environmentReady,
            evidenceHealthy,
            recentRounds,
            checkSummaries);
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
            Steps =
            [
                new StatusCheckStep("数据连接", PublicStatusState.UNKNOWN, "当前无法读取检查数据。")
            ]
        }).ToArray() ?? PublicCheckCatalog.All.Select(definition => EmptyCheck(definition, "当前无法读取检查数据，请稍后重试。")).ToArray();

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
            checks);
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
        IReadOnlyList<MonitorRound> rounds)
    {
        var latestRun = latest?.RunFor(definition.ScenarioId);
        var state = StateFor(latestRun, latest);
        var reason = ReasonFor(latestRun, latest);
        var recentStates = rounds.Select(round => StateFor(round.RunFor(definition.ScenarioId), round)).ToArray();
        var steps = BuildSafeSteps(latestRun, latest);

        return new StatusCheckSummary(
            definition.Key,
            definition.BusinessName,
            state,
            latestRun?.EndedAtUtc ?? latestRun?.StartedAtUtc,
            latestRun?.DurationMs,
            reason,
            recentStates,
            steps);
    }

    private static StatusCheckSummary EmptyCheck(PublicCheckDefinition definition, string reason) => new(
        definition.Key,
        definition.BusinessName,
        PublicStatusState.UNKNOWN,
        null,
        null,
        reason,
        [],
        [new StatusCheckStep("检查结果", PublicStatusState.UNKNOWN, reason)]);

    private static IReadOnlyList<StatusCheckStep> BuildSafeSteps(RunnerRunSource? run, MonitorRound? round)
    {
        if (run is null)
            return [new StatusCheckStep("检查结果", StateFor(run, round), ReasonFor(run, round))];

        var resultState = StateFor(run, round);
        var evidenceState = !IsTerminal(run.State)
            ? PublicStatusState.CHECKING
            : IsVerified(run) ? PublicStatusState.HEALTHY : PublicStatusState.ATTENTION;
        var safeSteps = new List<StatusCheckStep>();
        var seenCaseIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var step in run.Steps)
        {
            var caseId = step.CaseId?.Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(caseId) || !seenCaseIds.Add(caseId) ||
                !IsStepForScenario(run.ScenarioId, caseId) ||
                !SafeStepNames.TryGetValue(caseId, out var businessName))
                continue;
            safeSteps.Add(new StatusCheckStep(
                businessName,
                StateForStep(step.State),
                SafeStepReason(step.State)));
        }

        if (safeSteps.Count == 0)
            safeSteps.Add(new StatusCheckStep("检查结果", resultState, ResultExplanation(run)));
        safeSteps.Add(new StatusCheckStep(
            "证据校验",
            evidenceState,
            !IsTerminal(run.State)
                ? "检查结束后再校验证据。"
                : IsVerified(run) ? "检查记录完整，可供追溯。" : "检查记录未通过完整性校验。"));
        return safeSteps;
    }

    private static bool IsStepForScenario(string scenarioId, string caseId) =>
        ScenarioStepPrefixes.TryGetValue(scenarioId, out var prefix) &&
        caseId.StartsWith(prefix, StringComparison.Ordinal);

    private static PublicStatusState StateForStep(string? state) => state?.Trim().ToUpperInvariant() switch
    {
        "PASSED" => PublicStatusState.HEALTHY,
        "PENDING" or "RUNNING" => PublicStatusState.CHECKING,
        "FAILED" or "BLOCKED" or "INCONCLUSIVE" or "ERROR" or "CANCELLED" or "INTERRUPTED" => PublicStatusState.ATTENTION,
        _ => PublicStatusState.UNKNOWN
    };

    private static string SafeStepReason(string? state) => state?.Trim().ToUpperInvariant() switch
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
        if (run.State is "PENDING" or "RUNNING") return PublicStatusState.CHECKING;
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

        if (!string.Equals(schedule.Cadence, "HOURLY_WEEKDAYS", StringComparison.Ordinal)) return null;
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
            ["R1-P009-UNSUPPORTED-SOFTWARE"] = "非 Revit 更新请求处理",
            ["ACS1-INVALID-JSON"] = "异常请求处理",
            ["ACS1-COMMAND-LIST"] = "可用命令读取",
            ["ACS1-COMMAND-SCHEMA"] = "命令参数说明读取",
            ["ACS1-COMPAT-PAGE-POST"] = "兼容下载页面写入拒绝",
            ["ACS1-COMPAT-OTHER-FILE-404"] = "兼容下载文件名拒绝",
            ["E3-P010-STATUS"] = "Revit 客户端状态",
            ["E3-P011-REGISTRY"] = "Revit 可用功能列表",
            ["CC1-PRE-STATUS"] = "运行前客户端状态",
            ["CC1-PRE-REGISTRY"] = "运行前命令能力",
            ["CC1-FIRST"] = "第一项只读命令",
            ["CC1-SECOND"] = "第二项只读命令",
            ["A2-P017-CONVERSATIONS-BEFORE"] = "运行前会话记录",
            ["A2-P016-ORCHESTRATION"] = "AI 只读命令编排",
            ["A2-P017-CONVERSATIONS-AFTER"] = "新会话绑定",
            ["A2-P018-MESSAGES"] = "会话消息确认",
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
        public RunnerRunSource? RunFor(string scenarioId) =>
            _runsByScenario.TryGetValue(scenarioId, out var run) ? run : null;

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
        PublicStatusState.HEALTHY => ("最近检查未发现异常", "七项固定检查均已完成，记录完整且仍在有效期内。"),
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
