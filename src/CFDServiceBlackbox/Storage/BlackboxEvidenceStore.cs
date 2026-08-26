using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CFDServiceBlackbox.Configuration;
using CFDServiceBlackbox.Models;

namespace CFDServiceBlackbox.Storage;

public sealed record BlackboxFinalCommitResult(bool Committed, string? FailureReason = null);

public interface IBlackboxEvidenceStore
{
    string RootDirectory { get; }
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task CreateRunAsync(BlackboxRunResult result, CancellationToken cancellationToken = default);
    Task WriteResultAsync(BlackboxRunResult result, CancellationToken cancellationToken = default);
    Task AppendEventAsync(string runId, BlackboxRunEvent runEvent, CancellationToken cancellationToken = default);
    Task<BlackboxFinalCommitResult> CommitFinalAsync(
        BlackboxRunResult result,
        BlackboxRunEvent completionEvent,
        CancellationToken cancellationToken = default);
    Task<BlackboxRunResult?> ReadRunAsync(string runId, CancellationToken cancellationToken = default);
    Task<BlackboxHistoryResult> ListRunsAsync(CancellationToken cancellationToken = default);
    string GetPublicPath(string runId, string fileName);
}

public sealed class BlackboxEvidenceStore : IBlackboxEvidenceStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };
    private static readonly JsonSerializerOptions EventJsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _committedRuns = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _rootDirectory;

    public BlackboxEvidenceStore(string contentRoot, string runtimeRoot = "runtime/blackbox-runs")
    {
        if (string.IsNullOrWhiteSpace(contentRoot))
            throw new ArgumentException("Content root is required.", nameof(contentRoot));
        _rootDirectory = BlackboxOptions.ResolveRuntimeRoot(contentRoot, runtimeRoot);
    }

    public string RootDirectory => _rootDirectory;

    public Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(RunsDirectory());
        return Task.CompletedTask;
    }

    public async Task CreateRunAsync(BlackboxRunResult result, CancellationToken cancellationToken = default)
    {
        ValidateRunId(result.RunId);
        await WithLockAsync(result.RunId, async () =>
        {
            EnsureMutable(result.RunId);
            Directory.CreateDirectory(RunDirectory(result.RunId));
            result.Evidence = BuildEvidence(result.RunId);
            await WriteResultCoreAsync(result, cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    public Task WriteResultAsync(BlackboxRunResult result, CancellationToken cancellationToken = default)
    {
        ValidateRunId(result.RunId);
        return WithLockAsync(result.RunId, async () =>
        {
            EnsureMutable(result.RunId);
            await WriteResultCoreAsync(result, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public async Task AppendEventAsync(string runId, BlackboxRunEvent runEvent, CancellationToken cancellationToken = default)
    {
        ValidateRunId(runId);
        await WithLockAsync(runId, async () =>
        {
            EnsureMutable(runId);
            var path = EventsPath(runId);
            Directory.CreateDirectory(RunDirectory(runId));
            var json = JsonSerializer.Serialize(runEvent, EventJsonOptions);
            await File.AppendAllTextAsync(path, json + Environment.NewLine, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<BlackboxFinalCommitResult> CommitFinalAsync(
        BlackboxRunResult result,
        BlackboxRunEvent completionEvent,
        CancellationToken cancellationToken = default)
    {
        ValidateRunId(result.RunId);
        try
        {
            return await WithLockAsync(result.RunId, async () =>
            {
                if (IsCommitted(result.RunId))
                    return new BlackboxFinalCommitResult(false, "FINAL_EVIDENCE_ALREADY_COMMITTED");

                var commitId = string.IsNullOrWhiteSpace(result.FinalCommitId)
                    ? Guid.NewGuid().ToString("N")
                    : result.FinalCommitId;
                result.FinalCommitId = commitId;
                result.Evidence = BuildEvidence(result.RunId);
                await WriteResultCoreAsync(result, cancellationToken).ConfigureAwait(false);

                var completed = completionEvent with { FinalCommitId = commitId };
                await AppendEventCoreAsync(result.RunId, completed, cancellationToken).ConfigureAwait(false);

                var resultPath = ResultPath(result.RunId);
                var eventsPath = EventsPath(result.RunId);
                var marker = new
                {
                    id = commitId,
                    result_sha256 = ComputeSha256(resultPath),
                    events_sha256 = ComputeSha256(eventsPath)
                };
                await WriteAtomicAsync(
                    FinalCommitPath(result.RunId),
                    JsonSerializer.Serialize(marker, JsonOptions),
                    cancellationToken).ConfigureAwait(false);
                _committedRuns[result.RunId] = 0;
                return new BlackboxFinalCommitResult(true);
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            return new BlackboxFinalCommitResult(false, ex.GetType().Name);
        }
    }

    public async Task<BlackboxRunResult?> ReadRunAsync(string runId, CancellationToken cancellationToken = default)
    {
        if (!IsSafeRunId(runId)) return null;
        var path = ResultPath(runId);
        if (!File.Exists(path)) return null;
        try
        {
            await using var stream = File.OpenRead(path);
            var result = await JsonSerializer.DeserializeAsync<BlackboxRunResult>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);
            if (result is null) return null;
            // The directory selected by the caller is the evidence identity. Never let a
            // deserialized run_id redirect integrity verification to another run directory.
            if (!string.Equals(result.RunId, runId, StringComparison.Ordinal))
                return Uncommitted(runId);
            if (!result.State.IsTerminal()) return result;
            if (string.IsNullOrWhiteSpace(result.FinalCommitId) ||
                !File.Exists(FinalCommitPath(runId)) ||
                !File.Exists(EventsPath(runId)))
                return Uncommitted(runId);
            return await VerifyCommitAsync(result, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            return Uncommitted(runId);
        }
    }

    public async Task<BlackboxHistoryResult> ListRunsAsync(CancellationToken cancellationToken = default)
    {
        var runs = new List<BlackboxRunResult>();
        var warnings = new List<BlackboxHistoryWarning>();
        if (!Directory.Exists(RunsDirectory()))
            return new BlackboxHistoryResult(runs, warnings);

        foreach (var directory in Directory.EnumerateDirectories(RunsDirectory()))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var id = Path.GetFileName(directory);
            var run = await ReadRunAsync(id, cancellationToken).ConfigureAwait(false);
            if (run is null) continue;
            if (run.State == BlackboxRunState.ERROR &&
                string.Equals(run.ObservedCode, "FINAL_EVIDENCE_NOT_COMMITTED", StringComparison.Ordinal))
            {
                warnings.Add(new BlackboxHistoryWarning(
                    "RUN_FINAL_EVIDENCE_NOT_COMMITTED",
                    id,
                    "FINAL_COMMIT_MISSING_OR_TAMPERED",
                    "最终黑盒证据缺少匹配提交标记，已从正常历史中隔离。"));
                continue;
            }
            runs.Add(run);
        }

        return new BlackboxHistoryResult(
            runs.OrderByDescending(item => item.StartedAtUtc).ToArray(),
            warnings);
    }

    public string GetPublicPath(string runId, string fileName)
    {
        ValidateRunId(runId);
        var normalized = fileName.Replace('\\', '/').TrimStart('/');
        if (normalized is not ("result.json" or "events.jsonl" or "final.commit"))
            throw new ArgumentException("Evidence file is not public.", nameof(fileName));
        return $"/runtime/blackbox-runs/runs/{Uri.EscapeDataString(runId)}/{normalized}";
    }

    private async Task<BlackboxRunResult> VerifyCommitAsync(BlackboxRunResult result, CancellationToken cancellationToken)
    {
        var markerPath = FinalCommitPath(result.RunId);
        try
        {
            using var markerDocument = JsonDocument.Parse(await File.ReadAllTextAsync(markerPath, cancellationToken).ConfigureAwait(false));
            var root = markerDocument.RootElement;
            var markerId = root.TryGetProperty("id", out var id) ? id.GetString() : null;
            var resultSha = root.TryGetProperty("result_sha256", out var r) ? r.GetString() : null;
            var eventsSha = root.TryGetProperty("events_sha256", out var e) ? e.GetString() : null;
            if (!string.Equals(markerId, result.FinalCommitId, StringComparison.Ordinal) ||
                !string.Equals(resultSha, ComputeSha256(ResultPath(result.RunId)), StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(eventsSha, ComputeSha256(EventsPath(result.RunId)), StringComparison.OrdinalIgnoreCase))
                return Uncommitted(result.RunId);

            var events = await File.ReadAllTextAsync(EventsPath(result.RunId), cancellationToken).ConfigureAwait(false);
            if (!events.Contains("\"type\":\"run.completed\"", StringComparison.Ordinal) ||
                !events.Contains($"\"final_commit_id\":\"{result.FinalCommitId}\"", StringComparison.Ordinal))
                return Uncommitted(result.RunId);
            result.EvidenceIntegrity = BlackboxEvidenceIntegrityStates.Verified;
            return result;
        }
        catch
        {
            return Uncommitted(result.RunId);
        }
    }

    private async Task<T> WithLockAsync<T>(string runId, Func<Task<T>> action, CancellationToken cancellationToken)
    {
        var gate = _locks.GetOrAdd(runId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { return await action().ConfigureAwait(false); }
        finally { gate.Release(); }
    }

    private async Task WithLockAsync(string runId, Func<Task> action, CancellationToken cancellationToken)
    {
        var gate = _locks.GetOrAdd(runId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { await action().ConfigureAwait(false); }
        finally { gate.Release(); }
    }

    private async Task AppendEventCoreAsync(string runId, BlackboxRunEvent runEvent, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(runEvent, EventJsonOptions);
        await File.AppendAllTextAsync(EventsPath(runId), json + Environment.NewLine, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
    }

    private async Task WriteResultCoreAsync(BlackboxRunResult result, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(RunDirectory(result.RunId));
        result.Evidence = BuildEvidence(result.RunId);
        var json = JsonSerializer.Serialize(result, JsonOptions);
        await WriteAtomicAsync(ResultPath(result.RunId), json, cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteAtomicAsync(string destination, string content, CancellationToken cancellationToken)
    {
        var temporary = destination + ".tmp." + Guid.NewGuid().ToString("N");
        await File.WriteAllTextAsync(temporary, content, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
        try { File.Move(temporary, destination, true); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private BlackboxEvidenceSummary BuildEvidence(string runId) => new()
    {
        RunDirectory = $"/runtime/blackbox-runs/runs/{Uri.EscapeDataString(runId)}/",
        ResultPath = GetPublicPath(runId, "result.json"),
        EventsPath = GetPublicPath(runId, "events.jsonl"),
        FinalCommitPath = GetPublicPath(runId, "final.commit")
    };

    private string RunsDirectory() => Path.Combine(_rootDirectory, "runs");
    private string RunDirectory(string id) => Path.Combine(RunsDirectory(), id);
    private string ResultPath(string id) => Path.Combine(RunDirectory(id), "result.json");
    private string EventsPath(string id) => Path.Combine(RunDirectory(id), "events.jsonl");
    private string FinalCommitPath(string id) => Path.Combine(RunDirectory(id), "final.commit");

    private bool IsCommitted(string runId) =>
        _committedRuns.ContainsKey(runId) || File.Exists(FinalCommitPath(runId));

    private void EnsureMutable(string runId)
    {
        if (IsCommitted(runId))
            throw new InvalidOperationException("Final evidence is immutable after commit.");
    }

    private static BlackboxRunResult Uncommitted(string runId) => new()
    {
        RunId = runId,
        State = BlackboxRunState.ERROR,
        ObservedCode = "FINAL_EVIDENCE_NOT_COMMITTED",
        ErrorCode = "FINAL_EVIDENCE_NOT_COMMITTED",
        EvidenceIntegrity = BlackboxEvidenceIntegrityStates.Failed,
        Message = "最终黑盒证据缺少匹配提交标记；本轮不能判定为通过。"
    };

    private static string ComputeSha256(string path) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    private static void ValidateRunId(string runId)
    {
        if (!IsSafeRunId(runId))
            throw new ArgumentException("Invalid run_id.", nameof(runId));
    }

    private static bool IsSafeRunId(string? runId) =>
        !string.IsNullOrWhiteSpace(runId) &&
        runId.Length <= 100 &&
        runId.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
        !runId.Contains("..", StringComparison.Ordinal) &&
        !runId.Contains('/') &&
        !runId.Contains('\\');
}
