using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CFDServiceBlackbox.Models;

namespace CFDServiceBlackbox.Acceptance;

internal sealed class AcceptanceBatchStore
{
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
            var loaded = await JsonSerializer.DeserializeAsync<AcceptanceBatchPersistentState>(
                stream,
                JsonOptions,
                cancellationToken).ConfigureAwait(false);
            if (loaded is null || !IsValidState(loaded))
                throw new InvalidDataException("Acceptance batch state is invalid.");
            _state = loaded;
        }
        catch (OperationCanceledException) { throw; }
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
            if (!AcceptanceBatchService.IsSafeBatchId(batch.BatchId) ||
                !AcceptanceBatchService.IsRestrictedLabel(batch.Label) ||
                !AcceptanceBatchService.IsSafeAlias(batch.DeviceAlias) ||
                !AcceptanceBatchService.IsSafeAlias(batch.TestModelAlias) ||
                !IsShortFingerprint(batch.AuthorizationReferenceFingerprint) ||
                batch.AuthorizedFromUtc.Offset != TimeSpan.Zero ||
                batch.AuthorizedUntilUtc.Offset != TimeSpan.Zero ||
                batch.AuthorizedFromUtc >= batch.AuthorizedUntilUtc ||
                batch.Tracks.Count != AcceptanceTrackIds.All.Count ||
                batch.Tracks.Select(track => track.TrackId).Distinct(StringComparer.Ordinal).Count() != batch.Tracks.Count)
                return false;

            var linkedAutomated = batch.Tracks.Any(track =>
                track.Kind == AcceptanceTrackKinds.Automated && track.RunId is not null);
            if (linkedAutomated != (batch.AutomatedEnvironment is not null) ||
                (batch.AutomatedEnvironment is not null && !IsValidEnvironment(batch.AutomatedEnvironment)))
                return false;

            foreach (var track in batch.Tracks)
            {
                if (AcceptanceTrackIds.AutomatedScenarioIds.TryGetValue(track.TrackId, out var scenarioId))
                {
                    var notLinked = track.Status == AcceptanceTrackStatuses.NotLinked && track.RunId is null;
                    var linkedTerminal = AcceptanceBatchService.IsSafeRunId(track.RunId) &&
                                         Enum.TryParse<BlackboxRunState>(track.Status, false, out var runState) &&
                                         runState.IsTerminal();
                    if (track.Kind != AcceptanceTrackKinds.Automated ||
                        track.ScenarioId != scenarioId ||
                        (!notLinked && !linkedTerminal) ||
                        track.ReviewerAlias is not null ||
                        track.EvidenceReference is not null ||
                        track.ObservedAtUtc is not null)
                        return false;
                }
                else if (AcceptanceTrackIds.Manual.Contains(track.TrackId, StringComparer.Ordinal))
                {
                    var notReviewed = track.Status == AcceptanceTrackStatuses.NotReviewed &&
                                      track.ReviewerAlias is null &&
                                      track.EvidenceReference is null &&
                                      track.ObservedAtUtc is null;
                    var reviewed = AcceptanceManualTrackStatuses.All.Contains(track.Status) &&
                                   AcceptanceBatchService.IsSafeAlias(track.ReviewerAlias) &&
                                   AcceptanceBatchService.IsControlledEvidenceReference(track.EvidenceReference) &&
                                   track.ObservedAtUtc is not null &&
                                   track.ObservedAtUtc.Value.Offset == TimeSpan.Zero &&
                                   track.ObservedAtUtc >= batch.AuthorizedFromUtc &&
                                   track.ObservedAtUtc <= batch.AuthorizedUntilUtc;
                    if (track.Kind != AcceptanceTrackKinds.Manual ||
                        track.ScenarioId is not null ||
                        track.RunId is not null ||
                        (!notReviewed && !reviewed))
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

    private static bool IsShortFingerprint(string value) =>
        value.Length == 16 && value.All(character =>
            character is >= '0' and <= '9' or >= 'a' and <= 'f');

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
        [JsonPropertyName("batches")]
        public List<AcceptanceBatch> Batches { get; set; } = [];
    }
}
