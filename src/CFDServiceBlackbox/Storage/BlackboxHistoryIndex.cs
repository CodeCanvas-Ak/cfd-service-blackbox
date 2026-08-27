using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CFDServiceBlackbox.Models;

namespace CFDServiceBlackbox.Storage;

internal sealed class BlackboxHistoryIndexDocument
{
    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; init; } = PersistenceSchema.CurrentVersion;

    [JsonPropertyName("generated_at_utc")]
    public DateTimeOffset GeneratedAtUtc { get; init; }

    [JsonPropertyName("source_run_ids")]
    public IReadOnlyList<string> SourceRunIds { get; init; } = [];

    [JsonPropertyName("entries")]
    public IReadOnlyList<BlackboxHistoryIndexEntry> Entries { get; init; } = [];

    [JsonPropertyName("warnings")]
    public IReadOnlyList<BlackboxHistoryWarning> Warnings { get; init; } = [];
}

internal sealed record BlackboxHistoryIndexEntry(
    [property: JsonPropertyName("run_id")] string RunId,
    [property: JsonPropertyName("scenario_id")] string ScenarioId,
    [property: JsonPropertyName("state")] BlackboxRunState State,
    [property: JsonPropertyName("started_at_utc")] DateTimeOffset StartedAtUtc);

internal sealed record BlackboxHistoryCursor(
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("started_at_utc_ticks")] long StartedAtUtcTicks,
    [property: JsonPropertyName("run_id")] string RunId,
    [property: JsonPropertyName("filter_fingerprint")] string FilterFingerprint);

internal static class BlackboxHistoryPaging
{
    public const int DefaultPageSize = 50;
    public const int MaximumPageSize = 200;

    private static readonly JsonSerializerOptions CursorJsonOptions = new(JsonSerializerDefaults.Web);

    public static BlackboxHistoryQuery Normalize(BlackboxHistoryQuery query)
    {
        var scenarioId = string.IsNullOrWhiteSpace(query.ScenarioId) ? null : query.ScenarioId.Trim();
        if (query.StartedFromUtc.HasValue && query.StartedToUtc.HasValue &&
            query.StartedFromUtc.Value > query.StartedToUtc.Value)
            throw new ArgumentException("started_from_utc must not be later than started_to_utc.");

        var terminalStates = query.TerminalStates?
            .Distinct()
            .OrderBy(state => state)
            .ToArray();
        if (terminalStates?.Any(state => !state.IsTerminal()) == true)
            throw new ArgumentException("state filters accept terminal run states only.");

        if (query.PageSize is < 1 or > MaximumPageSize)
            throw new ArgumentException($"page_size must be between 1 and {MaximumPageSize}.");

        return query with
        {
            ScenarioId = scenarioId,
            StartedFromUtc = query.StartedFromUtc?.ToUniversalTime(),
            StartedToUtc = query.StartedToUtc?.ToUniversalTime(),
            TerminalStates = terminalStates,
            Cursor = string.IsNullOrWhiteSpace(query.Cursor) ? null : query.Cursor.Trim()
        };
    }

    public static string FilterFingerprint(BlackboxHistoryQuery query)
    {
        var stateList = query.TerminalStates is null
            ? string.Empty
            : string.Join(',', query.TerminalStates.OrderBy(state => state).Select(state => state.ToString()));
        var canonical = string.Join('\n',
            query.ScenarioId ?? string.Empty,
            query.StartedFromUtc?.ToUniversalTime().ToString("O") ?? string.Empty,
            query.StartedToUtc?.ToUniversalTime().ToString("O") ?? string.Empty,
            stateList);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }

    public static string EncodeCursor(BlackboxHistoryIndexEntry entry, string filterFingerprint)
    {
        var cursor = new BlackboxHistoryCursor(
            1,
            entry.StartedAtUtc.UtcTicks,
            entry.RunId,
            filterFingerprint);
        return Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(cursor, CursorJsonOptions));
    }

    public static BlackboxHistoryCursor DecodeCursor(string cursor, string expectedFilterFingerprint)
    {
        try
        {
            var parsed = JsonSerializer.Deserialize<BlackboxHistoryCursor>(
                Base64UrlDecode(cursor),
                CursorJsonOptions);
            if (parsed is null || parsed.Version != 1 || string.IsNullOrWhiteSpace(parsed.RunId) ||
                !string.Equals(parsed.FilterFingerprint, expectedFilterFingerprint, StringComparison.Ordinal))
                throw new ArgumentException("cursor is invalid or belongs to different filters.");
            return parsed;
        }
        catch (ArgumentException)
        {
            throw;
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            throw new ArgumentException("cursor is invalid or belongs to different filters.", ex);
        }
    }

    public static bool IsAfterCursor(BlackboxHistoryIndexEntry entry, BlackboxHistoryCursor cursor)
    {
        var entryTicks = entry.StartedAtUtc.UtcTicks;
        return entryTicks < cursor.StartedAtUtcTicks ||
            (entryTicks == cursor.StartedAtUtcTicks &&
             string.CompareOrdinal(entry.RunId, cursor.RunId) < 0);
    }

    public static bool Matches(BlackboxHistoryIndexEntry entry, BlackboxHistoryQuery query)
    {
        if (query.ScenarioId is not null &&
            !string.Equals(entry.ScenarioId, query.ScenarioId, StringComparison.OrdinalIgnoreCase))
            return false;
        if (query.StartedFromUtc.HasValue && entry.StartedAtUtc < query.StartedFromUtc.Value)
            return false;
        if (query.StartedToUtc.HasValue && entry.StartedAtUtc > query.StartedToUtc.Value)
            return false;
        return query.TerminalStates is null || query.TerminalStates.Contains(entry.State);
    }

    public static IOrderedEnumerable<BlackboxHistoryIndexEntry> Order(
        IEnumerable<BlackboxHistoryIndexEntry> entries) =>
        entries.OrderByDescending(entry => entry.StartedAtUtc)
            .ThenByDescending(entry => entry.RunId, StringComparer.Ordinal);

    private static string Base64UrlEncode(ReadOnlySpan<byte> value) =>
        Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string value)
    {
        var normalized = value.Replace('-', '+').Replace('_', '/');
        normalized += (normalized.Length % 4) switch
        {
            0 => string.Empty,
            2 => "==",
            3 => "=",
            _ => throw new FormatException("Invalid base64url length.")
        };
        return Convert.FromBase64String(normalized);
    }
}
