using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CFDServiceBlackbox.Execution;
using CFDServiceBlackbox.Models;
using CFDServiceBlackbox.Observability;
using CFDServiceBlackbox.Storage;

namespace CFDServiceBlackbox.Acceptance;

public interface IAcceptanceBatchService
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task<AcceptanceBatchOperationResult> CreateAsync(
        AcceptanceBatchCreateRequest request,
        CancellationToken cancellationToken = default);
    Task<AcceptanceBatchOperationResult> UpdateTrackAsync(
        string batchId,
        string trackId,
        AcceptanceTrackUpdateRequest request,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AcceptanceBatch>> ListAsync(CancellationToken cancellationToken = default);
    Task<AcceptanceBatch?> GetAsync(string batchId, CancellationToken cancellationToken = default);
}

public sealed partial class AcceptanceBatchService : IAcceptanceBatchService
{
    private readonly AcceptanceBatchStore _store;
    private readonly IBlackboxRunManager _runs;
    private readonly TimeProvider _clock;
    private readonly IAuthenticatedMonitorStatusReader? _authenticatedMonitor;
    private readonly SemaphoreSlim _mutationGate = new(1, 1);
    private int _initialized;

    public AcceptanceBatchService(
        IBlackboxEvidenceStore evidence,
        IBlackboxRunManager runs,
        TimeProvider clock,
        IAuthenticatedMonitorStatusReader? authenticatedMonitor = null)
    {
        _store = new AcceptanceBatchStore(evidence.RootDirectory);
        _runs = runs;
        _clock = clock;
        _authenticatedMonitor = authenticatedMonitor;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _initialized, 1) != 0) return;
        try
        {
            await _store.InitializeAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            Volatile.Write(ref _initialized, 0);
            throw;
        }
    }

    public async Task<AcceptanceBatchOperationResult> CreateAsync(
        AcceptanceBatchCreateRequest request,
        CancellationToken cancellationToken = default)
    {
        EnsureInitialized();
        if (!TryNormalizeCreateRequest(request, out var normalized))
            return Failure("ACCEPTANCE_BATCH_INPUT_INVALID", "验收批次元数据不符合受控格式。");

        var now = _clock.GetUtcNow();
        var batch = new AcceptanceBatch
        {
            SchemaVersion = AcceptanceContract.CurrentSchemaVersion,
            ContractId = AcceptanceContract.CurrentId,
            BatchId = "ab_" + Guid.NewGuid().ToString("N"),
            Label = normalized.Label!,
            DeviceAlias = normalized.DeviceAlias!,
            TestModelAlias = normalized.TestModelAlias!,
            AuthorizationReferenceFingerprint = Fingerprint(normalized.AuthorizationReference!),
            AuthorizedFromUtc = normalized.AuthorizedFromUtc,
            AuthorizedUntilUtc = normalized.AuthorizedUntilUtc,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            EnvironmentProfile = BuildEnvironmentProfile(normalized),
            Tracks = BuildFixedTracks()
        };

        await _mutationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { await _store.AddAsync(batch, cancellationToken).ConfigureAwait(false); }
        finally { _mutationGate.Release(); }
        return Success(batch);
    }

    public async Task<AcceptanceBatchOperationResult> UpdateTrackAsync(
        string batchId,
        string trackId,
        AcceptanceTrackUpdateRequest request,
        CancellationToken cancellationToken = default)
    {
        EnsureInitialized();
        if (!IsSafeBatchId(batchId))
            return Failure("ACCEPTANCE_BATCH_NOT_FOUND", "找不到指定验收批次。");

        await _mutationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var batch = await _store.GetAsync(batchId, cancellationToken).ConfigureAwait(false);
            if (batch is null)
                return Failure("ACCEPTANCE_BATCH_NOT_FOUND", "找不到指定验收批次。");
            if (batch.ReadOnly)
                return Failure("ACCEPTANCE_BATCH_READ_ONLY", "旧契约验收批次已冻结，只允许读取。请为当前 2.0.8 契约创建新批次。");

            var track = batch.Tracks.SingleOrDefault(item =>
                string.Equals(item.TrackId, trackId, StringComparison.Ordinal));
            if (track is null)
                return Failure("ACCEPTANCE_TRACK_NOT_FOUND", "轨道不在固定验收 Registry 中。");

            AcceptanceBatchOperationResult? validationFailure;
            if (track.Kind == AcceptanceTrackKinds.Automated)
                validationFailure = await LinkAutomatedTrackAsync(batch, track, request, cancellationToken).ConfigureAwait(false);
            else
                validationFailure = UpdateManualTrack(batch, track, request);
            if (validationFailure is not null) return validationFailure;

            var now = _clock.GetUtcNow();
            track.UpdatedAtUtc = now;
            batch.UpdatedAtUtc = now;
            await _store.ReplaceAsync(batch, cancellationToken).ConfigureAwait(false);
            return Success(batch);
        }
        finally { _mutationGate.Release(); }
    }

    public async Task<IReadOnlyList<AcceptanceBatch>> ListAsync(CancellationToken cancellationToken = default)
    {
        EnsureInitialized();
        var batches = await _store.ListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var batch in batches)
            if (batch.ReadOnly)
                EnrichLegacyTracks(batch);
            else
                await RevalidateAutomatedTracksAsync(batch, cancellationToken).ConfigureAwait(false);
        return batches.OrderByDescending(batch => batch.CreatedAtUtc).ToArray();
    }

    public async Task<AcceptanceBatch?> GetAsync(string batchId, CancellationToken cancellationToken = default)
    {
        EnsureInitialized();
        if (!IsSafeBatchId(batchId)) return null;
        var batch = await _store.GetAsync(batchId, cancellationToken).ConfigureAwait(false);
        if (batch is not null)
        {
            if (batch.ReadOnly)
                EnrichLegacyTracks(batch);
            else
                await RevalidateAutomatedTracksAsync(batch, cancellationToken).ConfigureAwait(false);
        }
        return batch;
    }

    internal static bool IsSafeBatchId(string? batchId) =>
        !string.IsNullOrWhiteSpace(batchId) && BatchIdPattern().IsMatch(batchId);

    private async Task<AcceptanceBatchOperationResult?> LinkAutomatedTrackAsync(
        AcceptanceBatch batch,
        AcceptanceTrack track,
        AcceptanceTrackUpdateRequest request,
        CancellationToken cancellationToken)
    {
        if (!IsSafeRunId(request.RunId) ||
            request.Status is not null ||
            request.ReviewerAlias is not null ||
            request.EvidenceReference is not null ||
            request.ObservedAtUtc is not null ||
            request.RiskAuthorizationReference is not null ||
            request.AiSessionSummary is not null ||
            !TryNormalizeAttribution(request, out var attributionCategory, out var defectReference))
            return Failure("ACCEPTANCE_AUTOMATED_TRACK_INPUT_INVALID", "自动轨道只接受受控 run_id 关联。");

        var run = await _runs.GetAsync(request.RunId!, cancellationToken).ConfigureAwait(false);
        if (run is null)
            return Failure("ACCEPTANCE_RUN_NOT_FOUND", "找不到指定运行。");
        if (!run.State.IsTerminal())
            return Failure("ACCEPTANCE_RUN_NOT_TERMINAL", "运行尚未进入终态。");
        if (!string.Equals(run.EvidenceIntegrity, BlackboxEvidenceIntegrityStates.Verified, StringComparison.Ordinal))
            return Failure("ACCEPTANCE_RUN_EVIDENCE_NOT_VERIFIED", "运行最终证据未通过完整性校验。");
        if (!string.Equals(run.ScenarioId, track.ScenarioId, StringComparison.Ordinal))
            return Failure("ACCEPTANCE_RUN_SCENARIO_MISMATCH", "运行场景与固定验收轨道不匹配。");
        if (!IsInsideAuthorizationWindow(batch, run))
            return Failure("ACCEPTANCE_RUN_OUTSIDE_AUTHORIZATION_WINDOW", "运行不在本批次授权时间窗内。");
        if (!TryGetAutomatedEnvironment(run, out var environment))
            return Failure("ACCEPTANCE_RUN_ENVIRONMENT_UNVERIFIED", "运行缺少可验证的批准目标、设备或版本来源。");
        if (batch.AutomatedEnvironment is not null && !SameEnvironment(batch.AutomatedEnvironment, environment))
            return Failure("ACCEPTANCE_RUN_ENVIRONMENT_MISMATCH", "运行环境与本批次已冻结的自动化环境不一致。");
        if (BlackboxCaseCatalog.FindScenario(track.ScenarioId)?.RequiresAuthenticatedBrowserSession == true)
        {
            var authenticated = _authenticatedMonitor is not null &&
                (await _authenticatedMonitor.ReadAsync(cancellationToken).ConfigureAwait(false)).IsAuthenticatedSessionUsable;
            if (!authenticated)
                return Failure(
                    "ACCEPTANCE_AUTHENTICATED_BROWSER_EVIDENCE_REQUIRED",
                    "该自动轨道需要先通过认证浏览器 SSO/Django Session 门禁；未检测到可用认证 Session。");
        }

        batch.AutomatedEnvironment ??= environment;
        track.RunId = run.RunId;
        track.Status = run.State.ToString();
        track.ReviewerAlias = null;
        track.EvidenceReference = null;
        track.ObservedAtUtc = null;
        track.AttributionCategory = attributionCategory;
        track.InternalDefectReference = defectReference;
        return null;
    }

    private async Task RevalidateAutomatedTracksAsync(
        AcceptanceBatch batch,
        CancellationToken cancellationToken)
    {
        foreach (var track in batch.Tracks.Where(item =>
                     item.Kind == AcceptanceTrackKinds.Automated &&
                     !string.IsNullOrWhiteSpace(item.RunId)))
        {
            var run = await _runs.GetAsync(track.RunId!, cancellationToken).ConfigureAwait(false);
            if (run is null ||
                !run.State.IsTerminal() ||
                !string.Equals(run.EvidenceIntegrity, BlackboxEvidenceIntegrityStates.Verified, StringComparison.Ordinal) ||
                !string.Equals(run.ScenarioId, track.ScenarioId, StringComparison.Ordinal) ||
                !IsInsideAuthorizationWindow(batch, run) ||
                !TryGetAutomatedEnvironment(run, out var environment) ||
                batch.AutomatedEnvironment is null ||
                !SameEnvironment(batch.AutomatedEnvironment, environment))
            {
                track.Status = AcceptanceTrackStatuses.Invalidated;
                continue;
            }

            track.Status = run.State.ToString();
        }
    }

    private static bool IsInsideAuthorizationWindow(AcceptanceBatch batch, BlackboxRunResult run) =>
        run.StartedAtUtc >= batch.AuthorizedFromUtc &&
        run.EndedAtUtc is not null &&
        run.EndedAtUtc <= batch.AuthorizedUntilUtc;

    private static bool TryGetAutomatedEnvironment(
        BlackboxRunResult run,
        out AcceptanceAutomatedEnvironment environment)
    {
        var provenance = run.Provenance;
        if (provenance is null ||
            !string.Equals(provenance.TargetAlias, "approved-formal-server", StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(provenance.TargetEndpointFingerprint) ||
            string.IsNullOrWhiteSpace(provenance.DeviceFingerprint) ||
            string.IsNullOrWhiteSpace(provenance.ExpectedRevitVersion) ||
            string.IsNullOrWhiteSpace(provenance.ExpectedExecutorVersion))
        {
            environment = new AcceptanceAutomatedEnvironment();
            return false;
        }

        environment = new AcceptanceAutomatedEnvironment
        {
            TargetEndpointFingerprint = provenance.TargetEndpointFingerprint,
            DeviceFingerprint = provenance.DeviceFingerprint,
            ExpectedRevitVersion = provenance.ExpectedRevitVersion,
            ExpectedExecutorVersion = provenance.ExpectedExecutorVersion
        };
        return true;
    }

    private static bool SameEnvironment(
        AcceptanceAutomatedEnvironment left,
        AcceptanceAutomatedEnvironment right) =>
        string.Equals(left.TargetEndpointFingerprint, right.TargetEndpointFingerprint, StringComparison.Ordinal) &&
        string.Equals(left.DeviceFingerprint, right.DeviceFingerprint, StringComparison.Ordinal) &&
        string.Equals(left.ExpectedRevitVersion, right.ExpectedRevitVersion, StringComparison.Ordinal) &&
        string.Equals(left.ExpectedExecutorVersion, right.ExpectedExecutorVersion, StringComparison.Ordinal);

    private static AcceptanceBatchOperationResult? UpdateManualTrack(
        AcceptanceBatch batch,
        AcceptanceTrack track,
        AcceptanceTrackUpdateRequest request)
    {
        if (request.RunId is not null ||
            request.Status is null ||
            !AcceptanceManualTrackStatuses.All.Contains(request.Status) ||
            !IsSafeAlias(request.ReviewerAlias) ||
            !IsControlledEvidenceReference(request.EvidenceReference) ||
            request.ObservedAtUtc is null ||
            request.ObservedAtUtc.Value.Offset != TimeSpan.Zero ||
            request.ObservedAtUtc < batch.AuthorizedFromUtc ||
            request.ObservedAtUtc > batch.AuthorizedUntilUtc ||
            !TryNormalizeAttribution(request, out var attributionCategory, out var defectReference))
            return Failure("ACCEPTANCE_MANUAL_TRACK_INPUT_INVALID", "人工轨道复核字段不符合受控格式或授权时间窗。");

        var isRiskAccepted = string.Equals(
            request.Status,
            AcceptanceManualTrackStatuses.RiskAccepted,
            StringComparison.Ordinal);
        var isNotApplicable = string.Equals(
            request.Status,
            AcceptanceManualTrackStatuses.NotApplicable,
            StringComparison.Ordinal);
        if (isRiskAccepted && !string.Equals(track.TrackId, AcceptanceTrackIds.UpdateE2E, StringComparison.Ordinal) ||
            isNotApplicable && !string.Equals(track.TrackId, AcceptanceTrackIds.LegacyBootstrap, StringComparison.Ordinal) ||
            isRiskAccepted && !IsSafeAuthorizationReference(request.RiskAuthorizationReference) ||
            !isRiskAccepted && request.RiskAuthorizationReference is not null)
            return Failure("ACCEPTANCE_MANUAL_STATUS_NOT_ALLOWED", "NOT_APPLICABLE 仅允许 legacy_bootstrap；RISK_ACCEPTED 仅允许 update_e2e 且必须提供直接风险授权引用。");
        if (!track.AllowedStatuses.Contains(request.Status, StringComparer.Ordinal))
            return Failure("ACCEPTANCE_MANUAL_STATUS_NOT_ALLOWED", "人工轨道不允许该结论状态。");

        var isAiSession = string.Equals(track.TrackId, AcceptanceTrackIds.AiSession, StringComparison.Ordinal);
        if (!isAiSession && request.AiSessionSummary is not null)
            return Failure("ACCEPTANCE_AI_SESSION_SUMMARY_NOT_ALLOWED", "AI 会话脱敏摘要仅允许用于 ai_session 人工轨道。");
        if (request.AiSessionSummary is not null && !IsValidAiSessionSummary(request.AiSessionSummary))
            return Failure("ACCEPTANCE_AI_SESSION_SUMMARY_INVALID", "AI 会话脱敏摘要字段无效。");
        if (isAiSession &&
            string.Equals(request.Status, AcceptanceManualTrackStatuses.Passed, StringComparison.Ordinal) &&
            !IsPassingAiSessionSummary(request.AiSessionSummary))
            return Failure("ACCEPTANCE_AI_SESSION_SUMMARY_NOT_PASSING", "ai_session 标记 PASSED 时，脱敏摘要必须满足固定 SSE 与会话门禁。");

        track.Status = request.Status;
        track.RunId = null;
        track.ReviewerAlias = request.ReviewerAlias!.Trim();
        track.EvidenceReference = request.EvidenceReference;
        track.ObservedAtUtc = request.ObservedAtUtc;
        track.AttributionCategory = attributionCategory;
        track.InternalDefectReference = defectReference;
        track.RiskAuthorizationReferenceFingerprint = isRiskAccepted
            ? Fingerprint(request.RiskAuthorizationReference!.Trim())
            : null;
        track.AiSessionSummary = request.AiSessionSummary is null
            ? null
            : NormalizeAiSessionSummary(request.AiSessionSummary);
        return null;
    }

    internal static bool IsValidAiSessionSummary(AcceptanceAiSessionSummary summary)
    {
        var contentType = summary.ContentType?.Trim();
        var terminalEvent = summary.TerminalEvent?.Trim();
        return summary.HttpStatus is >= 100 and <= 599 &&
               !string.IsNullOrEmpty(contentType) &&
               contentType.Length <= 80 &&
               !contentType.Any(char.IsControl) &&
               terminalEvent is "done" or "error" &&
               summary.TextEventCount is >= 0 and <= 100_000 &&
               summary.ToolEventCount is >= 0 and <= 100_000 &&
               summary.RetryEventCount is >= 0 and <= 100_000 &&
               summary.FirstBusinessEventMs is >= 0 and <= 86_400_000 &&
               summary.TerminalEventMs is >= 0 and <= 86_400_000 &&
               (summary.TextEventCount > 0 || summary.FirstBusinessEventMs == 0) &&
               (summary.TextEventCount == 0 || summary.TerminalEventMs >= summary.FirstBusinessEventMs);
    }

    internal static bool IsPassingAiSessionSummary(AcceptanceAiSessionSummary? summary) =>
        summary is not null &&
        IsValidAiSessionSummary(summary) &&
        summary.HttpStatus == 200 &&
        string.Equals(summary.ContentType.Trim(), "text/event-stream", StringComparison.OrdinalIgnoreCase) &&
        summary.TextEventCount >= 1 &&
        summary.FirstBusinessEventMs <= 30_000 &&
        string.Equals(summary.TerminalEvent.Trim(), "done", StringComparison.Ordinal) &&
        summary.TerminalEventMs >= summary.FirstBusinessEventMs &&
        summary.TerminalEventMs <= 120_000 &&
        summary.ToolEventCount == 0 &&
        summary.RetryEventCount == 0 &&
        summary.ConversationPersisted &&
        summary.ProviderOrKeyInputNotRequired == true;

    internal static bool IsPassingPersistedAiSessionSummary(AcceptanceAiSessionSummary? summary) =>
        summary is not null &&
        IsValidAiSessionSummary(summary) &&
        summary.HttpStatus == 200 &&
        string.Equals(summary.ContentType.Trim(), "text/event-stream", StringComparison.OrdinalIgnoreCase) &&
        summary.TextEventCount >= 1 &&
        summary.FirstBusinessEventMs <= 30_000 &&
        string.Equals(summary.TerminalEvent.Trim(), "done", StringComparison.Ordinal) &&
        summary.TerminalEventMs >= summary.FirstBusinessEventMs &&
        summary.TerminalEventMs <= 120_000 &&
        summary.ToolEventCount == 0 &&
        summary.RetryEventCount == 0 &&
        summary.ConversationPersisted &&
        summary.ProviderOrKeyInputNotRequired is not false;

    private static AcceptanceAiSessionSummary NormalizeAiSessionSummary(AcceptanceAiSessionSummary summary) => new()
    {
        HttpStatus = summary.HttpStatus,
        ContentType = summary.ContentType.Trim(),
        TextEventCount = summary.TextEventCount,
        FirstBusinessEventMs = summary.FirstBusinessEventMs,
        TerminalEvent = summary.TerminalEvent.Trim(),
        TerminalEventMs = summary.TerminalEventMs,
        ToolEventCount = summary.ToolEventCount,
        RetryEventCount = summary.RetryEventCount,
        ConversationPersisted = summary.ConversationPersisted,
        ProviderOrKeyInputNotRequired = summary.ProviderOrKeyInputNotRequired
    };

    private static bool TryNormalizeCreateRequest(
        AcceptanceBatchCreateRequest request,
        out AcceptanceBatchCreateRequest normalized)
    {
        normalized = request;
        if (!IsRestrictedLabel(request.Label) ||
            !IsSafeAlias(request.DeviceAlias) ||
            !IsSafeAlias(request.TestModelAlias) ||
            !IsSafeAuthorizationReference(request.AuthorizationReference) ||
            request.AuthorizedFromUtc.Offset != TimeSpan.Zero ||
            request.AuthorizedUntilUtc.Offset != TimeSpan.Zero ||
            request.AuthorizedFromUtc >= request.AuthorizedUntilUtc ||
            !IsValidOptionalEnvironmentProfile(request))
            return false;

        normalized = request with
        {
            Label = request.Label!.Trim(),
            DeviceAlias = request.DeviceAlias!.Trim(),
            TestModelAlias = request.TestModelAlias!.Trim(),
            AuthorizationReference = request.AuthorizationReference!.Trim(),
            RevitVersion = request.RevitVersion?.Trim(),
            ExecutorVersion = request.ExecutorVersion?.Trim(),
            AuthorizationState = request.AuthorizationState?.Trim()
        };
        return true;
    }

    private static AcceptanceEnvironmentProfile? BuildEnvironmentProfile(AcceptanceBatchCreateRequest request) =>
        string.IsNullOrWhiteSpace(request.RevitVersion)
            ? null
            : new AcceptanceEnvironmentProfile
            {
                DeviceAlias = request.DeviceAlias!,
                TestModelAlias = request.TestModelAlias!,
                RevitVersion = request.RevitVersion!,
                ExecutorVersion = request.ExecutorVersion!,
                AuthorizationState = request.AuthorizationState!,
                LastOnlineAtUtc = request.LastOnlineAtUtc!.Value
            };

    private static bool IsValidOptionalEnvironmentProfile(AcceptanceBatchCreateRequest request)
    {
        var valuesPresent = new[]
        {
            !string.IsNullOrWhiteSpace(request.RevitVersion),
            !string.IsNullOrWhiteSpace(request.ExecutorVersion),
            !string.IsNullOrWhiteSpace(request.AuthorizationState),
            request.LastOnlineAtUtc is not null
        };
        return valuesPresent.All(present => present) &&
               string.Equals(request.RevitVersion!.Trim(), AcceptanceContract.CurrentRevitVersion, StringComparison.Ordinal) &&
               string.Equals(request.ExecutorVersion!.Trim(), AcceptanceContract.CurrentExecutorVersion, StringComparison.Ordinal) &&
               AcceptanceAuthorizationStates.All.Contains(request.AuthorizationState!.Trim()) &&
               request.LastOnlineAtUtc!.Value.Offset == TimeSpan.Zero &&
               request.LastOnlineAtUtc >= request.AuthorizedFromUtc &&
               request.LastOnlineAtUtc <= request.AuthorizedUntilUtc;
    }

    private static bool TryNormalizeAttribution(
        AcceptanceTrackUpdateRequest request,
        out string? category,
        out string? defectReference)
    {
        category = string.IsNullOrWhiteSpace(request.AttributionCategory)
            ? null
            : request.AttributionCategory.Trim();
        defectReference = string.IsNullOrWhiteSpace(request.InternalDefectReference)
            ? null
            : request.InternalDefectReference.Trim();
        if (category is null) return defectReference is null;
        return AcceptanceAttributionCategories.All.Contains(category) &&
               (defectReference is null || InternalDefectPattern().IsMatch(defectReference));
    }

    private static List<AcceptanceTrack> BuildFixedTracks()
    {
        return AcceptanceTrackCatalog.Current.Select(definition => new AcceptanceTrack
        {
            TrackId = definition.TrackId,
            Title = definition.Title,
            Description = definition.Description,
            RequirementIds = definition.RequirementIds,
            AllowedStatuses = definition.AllowedStatuses,
            Kind = definition.Kind,
            ScenarioId = definition.ScenarioId,
            Status = definition.Kind == AcceptanceTrackKinds.Automated
                ? AcceptanceTrackStatuses.NotLinked
                : AcceptanceTrackStatuses.NotReviewed
        }).ToList();
    }

    private static void EnrichLegacyTracks(AcceptanceBatch batch)
    {
        foreach (var track in batch.Tracks)
        {
            var definition = AcceptanceTrackCatalog.FindLegacy(track.TrackId);
            if (definition is null) continue;
            track.Title = definition.Title;
            track.Description = definition.Description;
            track.RequirementIds = definition.RequirementIds;
            track.AllowedStatuses = definition.AllowedStatuses;
        }
    }

    internal static bool IsRestrictedLabel(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var trimmed = value.Trim();
        return trimmed.Length <= 80 && trimmed.All(character =>
            !char.IsControl(character) &&
            (char.IsLetterOrDigit(character) || char.IsWhiteSpace(character) ||
             ".-_()（）[]【】".Contains(character, StringComparison.Ordinal)));
    }

    internal static bool IsSafeAlias(string? value) =>
        !string.IsNullOrWhiteSpace(value) && AliasPattern().IsMatch(value.Trim());

    private static bool IsSafeAuthorizationReference(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Trim().Length <= 256 &&
        !value.Any(char.IsControl);

    internal static bool IsControlledEvidenceReference(string? value) =>
        !string.IsNullOrWhiteSpace(value) && ControlledEvidencePattern().IsMatch(value);

    internal static bool IsSafeRunId(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Length <= 100 &&
        value.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
        !value.Contains("..", StringComparison.Ordinal) &&
        !value.Contains('/') &&
        !value.Contains('\\');

    private static string Fingerprint(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant()[..16];

    private void EnsureInitialized()
    {
        if (Volatile.Read(ref _initialized) == 0)
            throw new InvalidOperationException("Acceptance batch service is not initialized.");
    }

    private static AcceptanceBatchOperationResult Success(AcceptanceBatch batch) =>
        new(true, batch);

    private static AcceptanceBatchOperationResult Failure(string code, string message) =>
        new(false, null, code, message);

    [GeneratedRegex("^ab_[a-f0-9]{32}$", RegexOptions.CultureInvariant)]
    private static partial Regex BatchIdPattern();

    [GeneratedRegex("^[\\p{L}\\p{N}][\\p{L}\\p{N}._-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex AliasPattern();

    [GeneratedRegex("^controlled-evidence:[A-Za-z0-9][A-Za-z0-9._-]{0,95}$", RegexOptions.CultureInvariant)]
    private static partial Regex ControlledEvidencePattern();

    [GeneratedRegex("^internal-defect:[A-Za-z0-9][A-Za-z0-9._-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex InternalDefectPattern();
}
