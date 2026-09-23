using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CFDServiceBlackbox.Models;
using CFDServiceBlackbox.Storage;

namespace CFDServiceBlackbox.Acceptance;

internal sealed class AcceptanceBatchStore
{
    // Schema-v2 batches created before the Executor 2.0.8 contract migration
    // remain historical evidence and must stay readable after the active
    // contract id advances.
    private const string RetiredCurrentContractId = "revit-executor-formal-2.0.6";
    private const string PreviousFoundationTitle = "基础服务契约";
    private const string PreviousFoundationDescription =
        "验证正式入口、健康状态、Agent、ping 与 JSON 404。";

    private static readonly string[] PreviousFoundationRequirementIds =
        ["P0-01", "P0-02", "P0-03", "P0-04", "P0-05"];

    private const string PreviousReleaseDeploymentDescription =
        "复核 2.0.6 源码、发布提交、metadata 与部署证据。";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _directory;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private AcceptanceBatchPersistentState _state = new();

    public AcceptanceBatchStore(string evidenceRoot) =>
        _directory = Path.Combine(evidenceRoot, "acceptance-batches");

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_directory);
        if (!File.Exists(StatePath())) return;

        try
        {
            await using var stream = File.OpenRead(StatePath());
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            PersistenceSchema.IsLegacyUnversioned(document.RootElement);
            var loaded = document.RootElement.Deserialize<AcceptanceBatchPersistentState>(JsonOptions);
            if (loaded is null)
                throw new InvalidDataException("Acceptance batch state is invalid.");
            RetireCurrentMultiDeviceTracks(loaded);
            AddMissingCurrentTracks(loaded);
            if (!IsValidState(loaded))
                throw new InvalidDataException("Acceptance batch state is invalid.");
            loaded.SchemaVersion = PersistenceSchema.CurrentVersion;
            _state = loaded;
        }
        catch (OperationCanceledException) { throw; }
        catch (UnsupportedPersistenceSchemaException ex)
        {
            throw new InvalidDataException(ex.Message, ex);
        }
        catch (InvalidDataException) { throw; }
        catch (Exception ex)
        {
            throw new InvalidDataException("Acceptance batch state is invalid.", ex);
        }
    }

    public async Task<IReadOnlyList<AcceptanceBatch>> ListAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { return _state.Batches.Select(Clone).ToArray(); }
        finally { _gate.Release(); }
    }

    public async Task<AcceptanceBatch?> GetAsync(string batchId, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var batch = _state.Batches.SingleOrDefault(item =>
                string.Equals(item.BatchId, batchId, StringComparison.Ordinal));
            return batch is null ? null : Clone(batch);
        }
        finally { _gate.Release(); }
    }

    public async Task AddAsync(AcceptanceBatch batch, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_state.Batches.Any(item => string.Equals(item.BatchId, batch.BatchId, StringComparison.Ordinal)))
                throw new InvalidOperationException("Acceptance batch already exists.");
            _state.Batches.Add(Clone(batch));
            try { await SaveAsync(cancellationToken).ConfigureAwait(false); }
            catch
            {
                _state.Batches.RemoveAll(item => string.Equals(item.BatchId, batch.BatchId, StringComparison.Ordinal));
                throw;
            }
        }
        finally { _gate.Release(); }
    }

    public async Task ReplaceAsync(AcceptanceBatch batch, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var index = _state.Batches.FindIndex(item =>
                string.Equals(item.BatchId, batch.BatchId, StringComparison.Ordinal));
            if (index < 0) throw new KeyNotFoundException("Acceptance batch does not exist.");
            var previous = _state.Batches[index];
            _state.Batches[index] = Clone(batch);
            try { await SaveAsync(cancellationToken).ConfigureAwait(false); }
            catch
            {
                _state.Batches[index] = previous;
                throw;
            }
        }
        finally { _gate.Release(); }
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        var destination = StatePath();
        var temporary = destination + ".tmp." + Guid.NewGuid().ToString("N");
        await File.WriteAllTextAsync(
            temporary,
            JsonSerializer.Serialize(_state, JsonOptions),
            new UTF8Encoding(false),
            cancellationToken).ConfigureAwait(false);
        try { File.Move(temporary, destination, true); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private string StatePath() => Path.Combine(_directory, "state.json");

    private static AcceptanceBatch Clone(AcceptanceBatch batch) =>
        JsonSerializer.Deserialize<AcceptanceBatch>(JsonSerializer.Serialize(batch, JsonOptions), JsonOptions)
        ?? throw new InvalidDataException("Acceptance batch clone failed.");

    private static bool IsValidState(AcceptanceBatchPersistentState state)
    {
        if (state.Batches.Select(batch => batch.BatchId).Distinct(StringComparer.Ordinal).Count() != state.Batches.Count)
            return false;

        foreach (var batch in state.Batches)
        {
            var isLegacy = batch.SchemaVersion == AcceptanceContract.LegacySchemaVersion;
            var isRetiredCurrent = batch.SchemaVersion == AcceptanceContract.CurrentSchemaVersion &&
                                   string.Equals(batch.ContractId, RetiredCurrentContractId, StringComparison.Ordinal);
            var automatedScenarioIds = isLegacy
                ? AcceptanceTrackIds.LegacyAutomatedScenarioIds
                : AcceptanceTrackIds.AutomatedScenarioIds;
            var hasRetiredCurrentMultiDevice = !isLegacy && batch.Tracks.Any(track =>
                string.Equals(track.TrackId, AcceptanceTrackIds.MultiDevice, StringComparison.Ordinal));
            var manualTrackIds = isLegacy
                ? AcceptanceTrackIds.LegacyManual
                : hasRetiredCurrentMultiDevice
                    ? [.. AcceptanceTrackIds.Manual, AcceptanceTrackIds.MultiDevice]
                    : AcceptanceTrackIds.Manual;
            var allTrackIds = isLegacy
                ? AcceptanceTrackIds.LegacyAll
                : hasRetiredCurrentMultiDevice
                    ? [.. AcceptanceTrackIds.All, AcceptanceTrackIds.MultiDevice]
                    : AcceptanceTrackIds.All;
            if (!AcceptanceBatchService.IsSafeBatchId(batch.BatchId) ||
                batch.SchemaVersion is not (AcceptanceContract.LegacySchemaVersion or AcceptanceContract.CurrentSchemaVersion) ||
                !(isLegacy
                    ? string.Equals(batch.ContractId, AcceptanceContract.LegacyId, StringComparison.Ordinal)
                    : string.Equals(batch.ContractId, AcceptanceContract.CurrentId, StringComparison.Ordinal) || isRetiredCurrent) ||
                !AcceptanceBatchService.IsRestrictedLabel(batch.Label) ||
                !AcceptanceBatchService.IsSafeAlias(batch.DeviceAlias) ||
                !AcceptanceBatchService.IsSafeAlias(batch.TestModelAlias) ||
                !IsShortFingerprint(batch.AuthorizationReferenceFingerprint) ||
                batch.AuthorizedFromUtc.Offset != TimeSpan.Zero ||
                batch.AuthorizedUntilUtc.Offset != TimeSpan.Zero ||
                batch.AuthorizedFromUtc >= batch.AuthorizedUntilUtc ||
                batch.Tracks.Count != allTrackIds.Count ||
                batch.Tracks.Select(track => track.TrackId).Distinct(StringComparer.Ordinal).Count() != batch.Tracks.Count)
                return false;

            if (batch.EnvironmentProfile is not null &&
                (!AcceptanceBatchService.IsSafeAlias(batch.EnvironmentProfile.DeviceAlias) ||
                 !AcceptanceBatchService.IsSafeAlias(batch.EnvironmentProfile.TestModelAlias) ||
                 batch.EnvironmentProfile.DeviceAlias != batch.DeviceAlias ||
                 batch.EnvironmentProfile.TestModelAlias != batch.TestModelAlias ||
                 string.IsNullOrWhiteSpace(batch.EnvironmentProfile.RevitVersion) ||
                 string.IsNullOrWhiteSpace(batch.EnvironmentProfile.ExecutorVersion) ||
                 !AcceptanceAuthorizationStates.All.Contains(batch.EnvironmentProfile.AuthorizationState) ||
                 batch.EnvironmentProfile.LastOnlineAtUtc.Offset != TimeSpan.Zero ||
                 batch.EnvironmentProfile.LastOnlineAtUtc < batch.AuthorizedFromUtc ||
                 batch.EnvironmentProfile.LastOnlineAtUtc > batch.AuthorizedUntilUtc))
                return false;

            var linkedAutomated = batch.Tracks.Any(track =>
                track.Kind == AcceptanceTrackKinds.Automated && track.RunId is not null);
            if (linkedAutomated != (batch.AutomatedEnvironment is not null) ||
                (batch.AutomatedEnvironment is not null && !IsValidEnvironment(batch.AutomatedEnvironment)))
                return false;

            foreach (var track in batch.Tracks)
            {
                var definition = isLegacy
                    ? null
                    : string.Equals(track.TrackId, AcceptanceTrackIds.MultiDevice, StringComparison.Ordinal)
                        ? AcceptanceTrackCatalog.RetiredCurrentMultiDevice
                        : AcceptanceTrackCatalog.Find(track.TrackId);
                if (!isLegacy && !isRetiredCurrent && (definition is null || !MatchesPersistedDefinition(track, definition)))
                    return false;
                if ((track.AttributionCategory is null) != (track.InternalDefectReference is null) &&
                    track.AttributionCategory is null)
                    return false;
                if (track.AttributionCategory is not null &&
                    !AcceptanceAttributionCategories.All.Contains(track.AttributionCategory))
                    return false;
                if (track.InternalDefectReference is not null &&
                    (!track.InternalDefectReference.StartsWith("internal-defect:", StringComparison.Ordinal) ||
                     track.InternalDefectReference.Length > 80 ||
                     track.InternalDefectReference.Any(char.IsControl)))
                    return false;
                if (automatedScenarioIds.TryGetValue(track.TrackId, out var scenarioId))
                {
                    var automatedSummariesValid = track.TrackId switch
                    {
                        AcceptanceTrackIds.AiCommandOrchestration => track.SkillPackageSummary is null,
                        AcceptanceTrackIds.SkillPackage => track.AiCommandOrchestrationSummary is null,
                        _ => track.AiCommandOrchestrationSummary is null && track.SkillPackageSummary is null
                    };
                    var notLinked = track.Status == AcceptanceTrackStatuses.NotLinked && track.RunId is null;
                    var linkedTerminal = AcceptanceBatchService.IsSafeRunId(track.RunId) &&
                                         Enum.TryParse<BlackboxRunState>(track.Status, false, out var runState) &&
                                         runState.IsTerminal();
                    if (track.Kind != AcceptanceTrackKinds.Automated ||
                        track.ScenarioId != scenarioId ||
                        (!notLinked && !linkedTerminal) ||
                         track.ReviewerAlias is not null ||
                         track.EvidenceReference is not null ||
                         track.ObservedAtUtc is not null ||
                         track.RiskAuthorizationReferenceFingerprint is not null ||
                         track.AiSessionSummary is not null ||
                         !automatedSummariesValid)
                        return false;
                }
                else if (manualTrackIds.Contains(track.TrackId, StringComparer.Ordinal))
                {
                    if (track.AiCommandOrchestrationSummary is not null || track.SkillPackageSummary is not null)
                        return false;
                    var manualDefinition = isLegacy
                        ? AcceptanceTrackCatalog.FindLegacy(track.TrackId)
                        : string.Equals(track.TrackId, AcceptanceTrackIds.MultiDevice, StringComparison.Ordinal)
                            ? AcceptanceTrackCatalog.RetiredCurrentMultiDevice
                            : AcceptanceTrackCatalog.Find(track.TrackId);
                    var notReviewed = track.Status == AcceptanceTrackStatuses.NotReviewed &&
                                      track.ReviewerAlias is null &&
                                      track.EvidenceReference is null &&
                                      track.ObservedAtUtc is null &&
                                      track.AiSessionSummary is null;
                    var reviewed = AcceptanceManualTrackStatuses.All.Contains(track.Status) &&
                                   manualDefinition is not null &&
                                   manualDefinition.AllowedStatuses.Contains(track.Status, StringComparer.Ordinal) &&
                                   AcceptanceBatchService.IsSafeAlias(track.ReviewerAlias) &&
                                   AcceptanceBatchService.IsControlledEvidenceReference(track.EvidenceReference) &&
                                   track.ObservedAtUtc is not null &&
                                    track.ObservedAtUtc.Value.Offset == TimeSpan.Zero &&
                                    track.ObservedAtUtc >= batch.AuthorizedFromUtc &&
                                    track.ObservedAtUtc <= batch.AuthorizedUntilUtc;
                    var riskFingerprintValid = string.Equals(
                            track.Status,
                            AcceptanceManualTrackStatuses.RiskAccepted,
                            StringComparison.Ordinal)
                        ? string.Equals(track.TrackId, AcceptanceTrackIds.UpdateE2E, StringComparison.Ordinal) &&
                          track.RiskAuthorizationReferenceFingerprint is not null &&
                          IsShortFingerprint(track.RiskAuthorizationReferenceFingerprint)
                        : track.RiskAuthorizationReferenceFingerprint is null;
                    var notApplicableValid = !string.Equals(
                            track.Status,
                            AcceptanceManualTrackStatuses.NotApplicable,
                            StringComparison.Ordinal) ||
                        string.Equals(track.TrackId, AcceptanceTrackIds.LegacyBootstrap, StringComparison.Ordinal);
                    var aiSummaryValid = IsValidPersistedAiSessionSummary(batch, track);
                    if (track.Kind != AcceptanceTrackKinds.Manual ||
                        track.ScenarioId is not null ||
                        track.RunId is not null ||
                        (!notReviewed && (!reviewed || !riskFingerprintValid || !notApplicableValid || !aiSummaryValid)))
                        return false;
                }
                else
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool IsValidPersistedAiSessionSummary(AcceptanceBatch batch, AcceptanceTrack track)
    {
        if (batch.SchemaVersion != AcceptanceContract.CurrentSchemaVersion ||
            !string.Equals(track.TrackId, AcceptanceTrackIds.AiSession, StringComparison.Ordinal))
            return track.AiSessionSummary is null;

        // Existing schema-v2 batches predate this summary and remain readable.
        if (track.AiSessionSummary is null) return true;
        return AcceptanceBatchService.IsValidAiSessionSummary(track.AiSessionSummary) &&
               (!string.Equals(track.Status, AcceptanceManualTrackStatuses.Passed, StringComparison.Ordinal) ||
                AcceptanceBatchService.IsPassingPersistedAiSessionSummary(track.AiSessionSummary));
    }

    private static void RetireCurrentMultiDeviceTracks(AcceptanceBatchPersistentState state)
    {
        foreach (var batch in state.Batches.Where(batch =>
                     batch.SchemaVersion == AcceptanceContract.CurrentSchemaVersion))
        {
            batch.Tracks.RemoveAll(track =>
                string.Equals(track.TrackId, AcceptanceTrackIds.MultiDevice, StringComparison.Ordinal));
        }
    }

    private static void AddMissingCurrentTracks(AcceptanceBatchPersistentState state)
    {
        foreach (var batch in state.Batches.Where(batch =>
                     batch.SchemaVersion == AcceptanceContract.CurrentSchemaVersion))
        {
            var existing = batch.Tracks
                .Select(track => track.TrackId)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var definition in AcceptanceTrackCatalog.Current)
            {
                if (!existing.Add(definition.TrackId)) continue;
                var track = new AcceptanceTrack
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
                };
                var desiredIndex = TrackOrderIndex(definition.TrackId);
                var insertionIndex = batch.Tracks.FindIndex(existingTrack =>
                    TrackOrderIndex(existingTrack.TrackId) > desiredIndex);
                if (insertionIndex < 0) batch.Tracks.Add(track);
                else batch.Tracks.Insert(insertionIndex, track);
            }
        }
    }

    private static int TrackOrderIndex(string trackId)
    {
        for (var index = 0; index < AcceptanceTrackIds.All.Count; index++)
            if (string.Equals(AcceptanceTrackIds.All[index], trackId, StringComparison.Ordinal)) return index;
        return int.MaxValue;
    }

    private static bool IsShortFingerprint(string value) =>
        value.Length == 16 && value.All(character =>
            character is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static bool MatchesPersistedDefinition(
        AcceptanceTrack track,
        AcceptanceTrackDefinition definition)
    {
        if (MatchesPreviousFoundationDefinition(track)) return true;

        var descriptionMatches = string.Equals(
            track.Description,
            definition.Description,
            StringComparison.Ordinal) ||
            string.Equals(track.TrackId, AcceptanceTrackIds.ReleaseDeployment, StringComparison.Ordinal) &&
            string.Equals(track.Description, PreviousReleaseDeploymentDescription, StringComparison.Ordinal);
        return string.Equals(track.Title, definition.Title, StringComparison.Ordinal) &&
               descriptionMatches &&
               track.RequirementIds.SequenceEqual(definition.RequirementIds, StringComparer.Ordinal) &&
               track.AllowedStatuses.SequenceEqual(definition.AllowedStatuses, StringComparer.Ordinal);
    }

    private static bool MatchesPreviousFoundationDefinition(AcceptanceTrack track) =>
        string.Equals(track.TrackId, AcceptanceTrackIds.Foundation, StringComparison.Ordinal) &&
        string.Equals(track.Title, PreviousFoundationTitle, StringComparison.Ordinal) &&
        string.Equals(track.Description, PreviousFoundationDescription, StringComparison.Ordinal) &&
        track.RequirementIds.SequenceEqual(PreviousFoundationRequirementIds, StringComparer.Ordinal) &&
        track.AllowedStatuses.Count == 0;

    private static bool IsValidEnvironment(AcceptanceAutomatedEnvironment environment) =>
        IsProvenanceFingerprint(environment.TargetEndpointFingerprint) &&
        IsProvenanceFingerprint(environment.DeviceFingerprint) &&
        !string.IsNullOrWhiteSpace(environment.ExpectedRevitVersion) &&
        !string.IsNullOrWhiteSpace(environment.ExpectedExecutorVersion);

    private static bool IsProvenanceFingerprint(string value) =>
        value.StartsWith("sha256:", StringComparison.Ordinal) &&
        value.Length == 23 &&
        value[7..].All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');

    private sealed class AcceptanceBatchPersistentState
    {
        [JsonPropertyName("schema_version")]
        public int SchemaVersion { get; set; } = PersistenceSchema.CurrentVersion;

        [JsonPropertyName("batches")]
        public List<AcceptanceBatch> Batches { get; set; } = [];
    }
}
