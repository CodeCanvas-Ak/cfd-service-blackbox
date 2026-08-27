using System.Globalization;
using CFDServiceBlackbox.Models;
using CFDServiceBlackbox.Storage;
using Microsoft.AspNetCore.Http;

namespace CFDServiceBlackbox.Execution;

internal static class BlackboxHistoryQueryParser
{
    public static bool TryParse(
        IQueryCollection values,
        out BlackboxHistoryQuery query,
        out string? error)
    {
        query = new BlackboxHistoryQuery();
        error = null;

        if (!TryParseTimestamp(values["started_from_utc"], "started_from_utc", out var from, out error) ||
            !TryParseTimestamp(values["started_to_utc"], "started_to_utc", out var to, out error))
            return false;

        int? pageSize = null;
        var pageSizeText = values["page_size"].ToString();
        if (pageSizeText.Length > 0)
        {
            if (!int.TryParse(pageSizeText, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ||
                parsed is < 1 or > BlackboxHistoryPaging.MaximumPageSize)
            {
                error = $"page_size must be between 1 and {BlackboxHistoryPaging.MaximumPageSize}.";
                return false;
            }
            pageSize = parsed;
        }

        var states = new List<BlackboxRunState>();
        foreach (var token in values["state"].SelectMany(value =>
                     (value ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
        {
            if (!Enum.TryParse<BlackboxRunState>(token, ignoreCase: true, out var state) || !state.IsTerminal())
            {
                error = "state accepts terminal run states only.";
                return false;
            }
            states.Add(state);
        }

        query = new BlackboxHistoryQuery(
            values["scenario_id"].ToString(),
            from,
            to,
            states.Count == 0 ? null : states,
            pageSize ?? BlackboxHistoryPaging.DefaultPageSize,
            values["cursor"].ToString());
        try
        {
            query = BlackboxHistoryPaging.Normalize(query);
            if (query.Cursor is not null)
                BlackboxHistoryPaging.DecodeCursor(
                    query.Cursor,
                    BlackboxHistoryPaging.FilterFingerprint(query));
            return true;
        }
        catch (ArgumentException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static bool TryParseTimestamp(
        string? text,
        string parameterName,
        out DateTimeOffset? result,
        out string? error)
    {
        result = null;
        error = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!DateTimeOffset.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var parsed))
        {
            error = $"{parameterName} must be an ISO-8601 timestamp.";
            return false;
        }
        result = parsed;
        return true;
    }
}
