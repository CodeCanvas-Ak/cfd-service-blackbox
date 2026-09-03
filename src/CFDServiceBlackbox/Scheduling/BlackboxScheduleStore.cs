using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CFDServiceBlackbox.Scheduling;

internal sealed class BlackboxScheduleStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };
    private readonly string _directory;
    private readonly HashSet<string> _occurrences = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BlackboxScheduleLedgerEntry> _lastEntries = new(StringComparer.Ordinal);

    public BlackboxScheduleStore(string runtimeRoot) => _directory = Path.Combine(runtimeRoot, "schedules");

    public BlackboxSchedulePersistentState State { get; private set; } = new();
    public BlackboxSchedulePersistentState? HistoricalV2State { get; private set; }
    public BlackboxSchedulePersistentState? LegacyV1State { get; private set; }
    public bool HasHistoricalV2Artifacts { get; private set; }
    public bool HasLegacyV1Artifacts { get; private set; }
    public bool StateWritable { get; private set; } = true;
    public IReadOnlyCollection<BlackboxScheduleLedgerEntry> Occurrences => _lastEntries.Values;

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_directory);
        await LoadHistoricalAsync(cancellationToken).ConfigureAwait(false);
        if (File.Exists(StatePath()))
        {
            try
            {
                using var document = JsonDocument.Parse(await File.ReadAllTextAsync(StatePath(), cancellationToken).ConfigureAwait(false));
                ValidateV3(document.RootElement);
                State = document.RootElement.Deserialize<BlackboxSchedulePersistentState>(JsonOptions)
                    ?? throw new InvalidDataException("Schedule state is empty.");
            }
            catch (OperationCanceledException) { throw; }
            catch
            {
                State = IsolatedState("SCHEDULE_STATE_INVALID");
                StateWritable = false;
            }
        }

        if (File.Exists(LedgerPath()))
        {
            foreach (var line in await File.ReadAllLinesAsync(LedgerPath(), cancellationToken).ConfigureAwait(false))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    using var document = JsonDocument.Parse(line);
                    ValidateV3(document.RootElement);
                    var entry = document.RootElement.Deserialize<BlackboxScheduleLedgerEntry>(JsonOptions);
                    if (entry is null || string.IsNullOrWhiteSpace(entry.OccurrenceKey)) continue;
                    _occurrences.Add(entry.OccurrenceKey);
                    _lastEntries[entry.OccurrenceKey] = entry;
                }
                catch { State.SuspendedReason ??= "SCHEDULE_LEDGER_INVALID"; }
            }
        }
        RecoverLinkageFromLedger();
    }

    public bool HasOccurrence(string key) => _occurrences.Contains(key);

    public async Task<bool> TryClaimAsync(string scheduleId, string key, DateTimeOffset scheduledForUtc, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!_occurrences.Add(key)) return false;
        try
        {
            await AppendAsync(new BlackboxScheduleLedgerEntry
            {
                OccurrenceKey = key,
                ScheduleId = scheduleId,
                Status = "CLAIMED",
                ScheduledForUtc = scheduledForUtc,
                RecordedAtUtc = now
            }, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch
        {
            _occurrences.Remove(key);
            throw;
        }
    }

    public async Task AppendAsync(BlackboxScheduleLedgerEntry entry, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(entry, new JsonSerializerOptions(JsonOptions) { WriteIndented = false });
        await File.AppendAllTextAsync(LedgerPath(), json + Environment.NewLine, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
        _occurrences.Add(entry.OccurrenceKey);
        _lastEntries[entry.OccurrenceKey] = entry;
    }

    public async Task SaveStateAsync(CancellationToken cancellationToken)
    {
        if (!StateWritable)
            throw new InvalidOperationException("Invalid or unsupported v3 schedule state is isolated and must not be overwritten.");
        State.SchemaVersion = BlackboxScheduleConstants.ScheduleSchemaVersion;
        var destination = StatePath();
        var temporary = destination + ".tmp." + Guid.NewGuid().ToString("N");
        await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(State, JsonOptions), new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
        try { File.Move(temporary, destination, true); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private string StatePath() => Path.Combine(_directory, "state-v3.json");
    private string LedgerPath() => Path.Combine(_directory, "ledger-v3.jsonl");

    private async Task LoadHistoricalAsync(CancellationToken cancellationToken)
    {
        HasHistoricalV2Artifacts = File.Exists(Path.Combine(_directory, "state-v2.json")) || File.Exists(Path.Combine(_directory, "ledger-v2.jsonl"));
        HasLegacyV1Artifacts = File.Exists(Path.Combine(_directory, "state.json")) || File.Exists(Path.Combine(_directory, "ledger.jsonl"));
        HistoricalV2State = await TryReadHistoricalStateAsync(Path.Combine(_directory, "state-v2.json"), "HISTORICAL_V2_STATE_INVALID", cancellationToken).ConfigureAwait(false);
        LegacyV1State = await TryReadHistoricalStateAsync(Path.Combine(_directory, "state.json"), "LEGACY_V1_STATE_INVALID", cancellationToken).ConfigureAwait(false);
    }

    private static async Task<BlackboxSchedulePersistentState?> TryReadHistoricalStateAsync(string path, string invalidReason, CancellationToken cancellationToken)
    {
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<BlackboxSchedulePersistentState>(await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false), JsonOptions);
        }
        catch (OperationCanceledException) { throw; }
        catch { return IsolatedState(invalidReason); }
    }

    private static void ValidateV3(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("schema_version", out var version) ||
            !version.TryGetInt32(out var value) || value != BlackboxScheduleConstants.ScheduleSchemaVersion)
            throw new InvalidDataException("Schedule persistence must use schema_version 3.");
    }

    private static BlackboxSchedulePersistentState IsolatedState(string reason) => new()
    {
        Configuration = new BlackboxScheduleConfiguration { Enabled = false, Valid = false },
        SuspendedReason = reason
    };

    private void RecoverLinkageFromLedger()
    {
        if (string.IsNullOrWhiteSpace(State.TrackedOccurrenceKey))
        {
            State.TrackedOccurrenceKey = _lastEntries.Values
                .Where(entry => entry.Status is "CLAIMED" or "STARTED")
                .OrderByDescending(entry => entry.RecordedAtUtc)
                .Select(entry => entry.OccurrenceKey)
                .FirstOrDefault();
        }
        if (string.IsNullOrWhiteSpace(State.TrackedOccurrenceKey) || !_lastEntries.TryGetValue(State.TrackedOccurrenceKey, out var last)) return;
        if (last.Status == "STARTED" && !string.IsNullOrWhiteSpace(last.RunId))
        {
            State.TrackedRunId = last.RunId;
            State.LastTrigger ??= ToTrigger(last);
        }
        else if (last.Status != "CLAIMED")
        {
            State.TrackedRunId = null;
            State.TrackedOccurrenceKey = null;
        }
    }

    public static BlackboxScheduleTrigger ToTrigger(BlackboxScheduleLedgerEntry entry) => new()
    {
        Status = entry.Status,
        ScheduledForUtc = entry.ScheduledForUtc,
        ScheduledForLocal = entry.ScheduledForUtc.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd'T'HH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture),
        RecordedAtUtc = entry.RecordedAtUtc,
        RunId = entry.RunId,
        RunTerminalState = entry.RunTerminalState,
        EvidenceIntegrity = entry.EvidenceIntegrity,
        Reason = entry.Reason
    };
}
