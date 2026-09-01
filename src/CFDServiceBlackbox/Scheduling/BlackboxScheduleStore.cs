using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CFDServiceBlackbox.Storage;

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

    public BlackboxScheduleStore(string runtimeRoot) =>
        _directory = Path.Combine(runtimeRoot, "schedules");

    public BlackboxSchedulePersistentState State { get; private set; } = new();
    public BlackboxSchedulePersistentState? LegacyState { get; private set; }
    public bool HasLegacyArtifacts { get; private set; }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_directory);
        await LoadLegacyStateAsync(cancellationToken).ConfigureAwait(false);
        if (File.Exists(StatePath()))
        {
            try
            {
                await using var stream = File.OpenRead(StatePath());
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
                PersistenceSchema.IsLegacyUnversioned(document.RootElement);
                State = document.RootElement.Deserialize<BlackboxSchedulePersistentState>(JsonOptions)
                    ?? throw new InvalidDataException("Schedule state is empty.");
                State.SchemaVersion = PersistenceSchema.CurrentVersion;
            }
            catch (OperationCanceledException) { throw; }
            catch (UnsupportedPersistenceSchemaException)
            {
                State = IsolatedState("SCHEDULE_STATE_SCHEMA_UNSUPPORTED");
            }
            catch
            {
                State = IsolatedState("SCHEDULE_STATE_INVALID");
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
                    PersistenceSchema.IsLegacyUnversioned(document.RootElement);
                    var entry = document.RootElement.Deserialize<BlackboxScheduleLedgerEntry>(JsonOptions);
                    if (entry is not null && !string.IsNullOrWhiteSpace(entry.OccurrenceKey))
                    {
                        entry.SchemaVersion = PersistenceSchema.CurrentVersion;
                        _occurrences.Add(entry.OccurrenceKey);
                        _lastEntries[entry.OccurrenceKey] = entry;
                    }
                }
                catch (UnsupportedPersistenceSchemaException)
                {
                    State.SuspendedReason ??= "SCHEDULE_LEDGER_SCHEMA_UNSUPPORTED";
                }
                catch (JsonException)
                {
                    State.SuspendedReason ??= "SCHEDULE_LEDGER_INVALID";
                }
                catch (InvalidDataException)
                {
                    State.SuspendedReason ??= "SCHEDULE_LEDGER_INVALID";
                }
            }
        }
        RecoverLinkageFromLedger();
    }

    public bool HasOccurrence(string occurrenceKey) => _occurrences.Contains(occurrenceKey);

    public async Task<bool> TryClaimAsync(
        string scheduleId,
        string occurrenceKey,
        DateTimeOffset scheduledForUtc,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (!_occurrences.Add(occurrenceKey)) return false;
        try
        {
            await AppendAsync(new BlackboxScheduleLedgerEntry
            {
                OccurrenceKey = occurrenceKey,
                ScheduleId = scheduleId,
                Status = "CLAIMED",
                ScheduledForUtc = scheduledForUtc,
                RecordedAtUtc = now
            }, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch
        {
            _occurrences.Remove(occurrenceKey);
            throw;
        }
    }

    public async Task AppendAsync(BlackboxScheduleLedgerEntry entry, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(entry, new JsonSerializerOptions(JsonOptions) { WriteIndented = false });
        await File.AppendAllTextAsync(LedgerPath(), json + Environment.NewLine, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
        _lastEntries[entry.OccurrenceKey] = entry;
    }

    public async Task SaveStateAsync(CancellationToken cancellationToken)
    {
        var destination = StatePath();
        var temporary = destination + ".tmp." + Guid.NewGuid().ToString("N");
        await File.WriteAllTextAsync(
            temporary,
            JsonSerializer.Serialize(State, JsonOptions),
            new UTF8Encoding(false),
            cancellationToken).ConfigureAwait(false);
        try { File.Move(temporary, destination, true); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private string StatePath() => Path.Combine(_directory, "state-v2.json");
    private string LedgerPath() => Path.Combine(_directory, "ledger-v2.jsonl");
    private string LegacyStatePath() => Path.Combine(_directory, "state.json");
    private string LegacyLedgerPath() => Path.Combine(_directory, "ledger.jsonl");

    private async Task LoadLegacyStateAsync(CancellationToken cancellationToken)
    {
        HasLegacyArtifacts = File.Exists(LegacyStatePath()) || File.Exists(LegacyLedgerPath());
        if (!File.Exists(LegacyStatePath())) return;
        try
        {
            await using var stream = File.OpenRead(LegacyStatePath());
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            PersistenceSchema.IsLegacyUnversioned(document.RootElement);
            LegacyState = document.RootElement.Deserialize<BlackboxSchedulePersistentState>(JsonOptions);
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            LegacyState = new BlackboxSchedulePersistentState
            {
                Configuration = new BlackboxScheduleConfiguration { Enabled = false, Valid = false },
                SuspendedReason = "LEGACY_SCHEDULE_STATE_INVALID"
            };
        }
    }

    private static BlackboxSchedulePersistentState IsolatedState(string reason) => new()
    {
        SchemaVersion = PersistenceSchema.CurrentVersion,
        Configuration = new BlackboxScheduleConfiguration(),
        SuspendedReason = reason
    };

    private void RecoverLinkageFromLedger()
    {
        if (string.IsNullOrWhiteSpace(State.TrackedOccurrenceKey))
        {
            var incomplete = _lastEntries.Values
                .Where(entry => entry.Status is "CLAIMED" or "STARTED")
                .OrderByDescending(entry => entry.RecordedAtUtc)
                .FirstOrDefault();
            if (incomplete is not null)
                State.TrackedOccurrenceKey = incomplete.OccurrenceKey;
        }

        if (string.IsNullOrWhiteSpace(State.TrackedOccurrenceKey) ||
            !_lastEntries.TryGetValue(State.TrackedOccurrenceKey, out var last))
            return;

        if (last.Status == "STARTED" && !string.IsNullOrWhiteSpace(last.RunId))
        {
            State.TrackedRunId = last.RunId;
            State.LastTrigger ??= ToTrigger(last);
            return;
        }

        if (last.Status != "CLAIMED")
        {
            State.TrackedRunId = null;
            State.TrackedOccurrenceKey = null;
            if (last.Status != "COMPLETED")
                State.LastTrigger ??= ToTrigger(last);
        }
    }

    private static BlackboxScheduleTrigger ToTrigger(BlackboxScheduleLedgerEntry entry) => new()
    {
        Status = entry.Status,
        ScheduledForUtc = entry.ScheduledForUtc,
        ScheduledForLocal = entry.ScheduledForUtc.ToOffset(TimeSpan.FromHours(8))
            .ToString("yyyy-MM-dd'T'HH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture),
        RecordedAtUtc = entry.RecordedAtUtc,
        RunId = entry.RunId,
        Reason = entry.Reason
    };
}
