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
    Task<BlackboxHistoryResult> ListRunsAsync(
        BlackboxHistoryQuery query,
        CancellationToken cancellationToken = default) => ListRunsAsync(cancellationToken);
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

    private readonly ConcurrentDictionary<string, RunLock> _locks = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _initializeGate = new(1, 1);
    private readonly SemaphoreSlim _historyIndexGate = new(1, 1);
    private readonly IDurableEvidenceFileWriter _files;
    private readonly string _rootDirectory;
    private int _historyIndexDirty = 1;
    private int _initialized;

    public BlackboxEvidenceStore(string contentRoot, string runtimeRoot = "runtime/blackbox-runs")
        : this(contentRoot, runtimeRoot, new DurableEvidenceFileWriter())
    {
    }

    internal BlackboxEvidenceStore(
        string contentRoot,
        string runtimeRoot,
        IDurableEvidenceFileWriter files)
    {
        if (string.IsNullOrWhiteSpace(contentRoot))
            throw new ArgumentException("Content root is required.", nameof(contentRoot));
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _rootDirectory = BlackboxOptions.ResolveRuntimeRoot(contentRoot, runtimeRoot);
    }

    public string RootDirectory => _rootDirectory;
    internal int RunLockCount => _locks.Count;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _initialized) != 0) return;
        await _initializeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Volatile.Read(ref _initialized) != 0) return;
            Directory.CreateDirectory(RunsDirectory());
            await RecoverInterruptedRunsAsync(cancellationToken).ConfigureAwait(false);
            await RebuildHistoryIndexAsync(cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref _initialized, 1);
        }
        finally
        {
            _initializeGate.Release();
        }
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
        await SafeUpsertHistoryIndexAsync(result, cancellationToken).ConfigureAwait(false);
    }

    public Task WriteResultAsync(BlackboxRunResult result, CancellationToken cancellationToken = default)
    {
        ValidateRunId(result.RunId);
        return WriteResultAndIndexAsync(result, cancellationToken);
    }

    private async Task WriteResultAndIndexAsync(
        BlackboxRunResult result,
        CancellationToken cancellationToken)
    {
        await WithLockAsync(result.RunId, async () =>
        {
            EnsureMutable(result.RunId);
            await WriteResultCoreAsync(result, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
        await SafeUpsertHistoryIndexAsync(result, cancellationToken).ConfigureAwait(false);
    }

    public async Task AppendEventAsync(string runId, BlackboxRunEvent runEvent, CancellationToken cancellationToken = default)
    {
        ValidateRunId(runId);
        await WithLockAsync(runId, async () =>
        {
            EnsureMutable(runId);
            Directory.CreateDirectory(RunDirectory(runId));
            var json = JsonSerializer.Serialize(
                runEvent with { SchemaVersion = PersistenceSchema.CurrentVersion },
                EventJsonOptions);
            await _files.AppendJsonLineAtomicAsync(EventsPath(runId), json, cancellationToken).ConfigureAwait(false);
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
            var commit = await WithLockAsync(result.RunId, async () =>
            {
                return await CommitFinalCoreAsync(result, completionEvent, cancellationToken).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
            if (commit.Committed)
                await SafeUpsertHistoryIndexAsync(result, cancellationToken).ConfigureAwait(false);
            return commit;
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
            var result = await ReadResultFileAsync(path, cancellationToken).ConfigureAwait(false);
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
        catch (UnsupportedPersistenceSchemaException)
        {
            return UnsupportedSchema(runId);
        }
        catch
        {
            return Uncommitted(runId);
        }
    }

    public Task<BlackboxHistoryResult> ListRunsAsync(CancellationToken cancellationToken = default) =>
        ListRunsAsync(new BlackboxHistoryQuery(), cancellationToken);

    public async Task<BlackboxHistoryResult> ListRunsAsync(
        BlackboxHistoryQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var normalized = BlackboxHistoryPaging.Normalize(query);
        var filterFingerprint = BlackboxHistoryPaging.FilterFingerprint(normalized);
        var cursor = normalized.Cursor is null
            ? null
            : BlackboxHistoryPaging.DecodeCursor(normalized.Cursor, filterFingerprint);
        var pageSize = normalized.PageSize;

        await _historyIndexGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var (index, indexWarnings) = await LoadOrRebuildHistoryIndexAsync(cancellationToken).ConfigureAwait(false);
            var warnings = index.Warnings.Concat(indexWarnings).ToList();
            var runs = new List<BlackboxRunResult>();
            BlackboxHistoryIndexEntry? cursorAnchor = null;
            var hasMore = false;

            foreach (var entry in BlackboxHistoryPaging.Order(index.Entries))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (cursor is not null && !BlackboxHistoryPaging.IsAfterCursor(entry, cursor)) continue;
                if (!BlackboxHistoryPaging.Matches(entry, normalized)) continue;

                var run = await ReadRunAsync(entry.RunId, cancellationToken).ConfigureAwait(false);
                if (!TryAcceptHistoryRun(run, entry.RunId, warnings, out var accepted))
                {
                    cursorAnchor = entry;
                    continue;
                }

                if (pageSize.HasValue && runs.Count >= pageSize.Value)
                {
                    hasMore = true;
                    break;
                }

                runs.Add(accepted!);
                cursorAnchor = entry;
            }

            var nextCursor = hasMore && cursorAnchor is not null
                ? BlackboxHistoryPaging.EncodeCursor(cursorAnchor, filterFingerprint)
                : null;
            return new BlackboxHistoryResult(runs, warnings, nextCursor, hasMore);
        }
        finally
        {
            _historyIndexGate.Release();
        }
    }

    private async Task<(BlackboxHistoryIndexDocument Index, IReadOnlyList<BlackboxHistoryWarning> Warnings)>
        LoadOrRebuildHistoryIndexAsync(CancellationToken cancellationToken)
    {
        var fallbackWarnings = new List<BlackboxHistoryWarning>();
        if (Volatile.Read(ref _historyIndexDirty) == 0 && File.Exists(HistoryIndexPath()))
        {
            try
            {
                var bytes = await File.ReadAllBytesAsync(HistoryIndexPath(), cancellationToken).ConfigureAwait(false);
                using var document = JsonDocument.Parse(bytes);
                PersistenceSchema.IsLegacyUnversioned(document.RootElement);
                var index = JsonSerializer.Deserialize<BlackboxHistoryIndexDocument>(bytes, JsonOptions)
                    ?? throw new InvalidDataException("History index is empty.");
                ValidateHistoryIndex(index);
                return (index, fallbackWarnings);
            }
            catch (OperationCanceledException) { throw; }
            catch
            {
                fallbackWarnings.Add(new BlackboxHistoryWarning(
                    "HISTORY_INDEX_REBUILT",
                    "history-index",
                    "INDEX_MISSING_STALE_OR_CORRUPT",
                    "派生历史索引不可用，已从原始证据安全重建；原始证据未被修改。"));
            }
        }

        var rebuilt = await RebuildHistoryIndexCoreAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await WriteHistoryIndexAsync(rebuilt, cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref _historyIndexDirty, 0);
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            Volatile.Write(ref _historyIndexDirty, 1);
            fallbackWarnings.Add(new BlackboxHistoryWarning(
                "HISTORY_INDEX_NOT_PERSISTED",
                "history-index",
                "DERIVED_INDEX_WRITE_FAILED",
                "派生历史索引未能持久化；本次结果来自原始证据安全扫描。"));
        }
        return (rebuilt, fallbackWarnings);
    }

    private async Task RebuildHistoryIndexAsync(CancellationToken cancellationToken)
    {
        await _historyIndexGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var rebuilt = await RebuildHistoryIndexCoreAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await WriteHistoryIndexAsync(rebuilt, cancellationToken).ConfigureAwait(false);
                Volatile.Write(ref _historyIndexDirty, 0);
            }
            catch (OperationCanceledException) { throw; }
            catch
            {
                // A derived index write must not make otherwise readable evidence
                // unavailable. The first query will use the same safe scan path.
                Volatile.Write(ref _historyIndexDirty, 1);
            }
        }
        finally
        {
            _historyIndexGate.Release();
        }
    }

    private async Task<BlackboxHistoryIndexDocument> RebuildHistoryIndexCoreAsync(
        CancellationToken cancellationToken)
    {
        var sourceRunIds = EnumerateSafeRunIds();
        var entries = new List<BlackboxHistoryIndexEntry>(sourceRunIds.Count);
        var warnings = new List<BlackboxHistoryWarning>();
        foreach (var runId in sourceRunIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var run = await ReadRunAsync(runId, cancellationToken).ConfigureAwait(false);
            if (!TryAcceptHistoryRun(run, runId, warnings, out var accepted)) continue;
            entries.Add(ToHistoryIndexEntry(accepted!));
        }

        return new BlackboxHistoryIndexDocument
        {
            GeneratedAtUtc = DateTimeOffset.UtcNow,
            SourceRunIds = sourceRunIds,
            Entries = BlackboxHistoryPaging.Order(entries).ToArray(),
            Warnings = warnings
        };
    }

    private async Task SafeUpsertHistoryIndexAsync(
        BlackboxRunResult result,
        CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _initialized) == 0)
        {
            Volatile.Write(ref _historyIndexDirty, 1);
            return;
        }

        var entered = false;
        try
        {
            await _historyIndexGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            entered = true;
            var (index, _) = await LoadOrRebuildHistoryIndexAsync(cancellationToken).ConfigureAwait(false);
            var entries = index.Entries
                .Where(entry => !string.Equals(entry.RunId, result.RunId, StringComparison.OrdinalIgnoreCase))
                .Append(ToHistoryIndexEntry(result));
            var sourceRunIds = index.SourceRunIds
                .Append(result.RunId)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToArray();
            var updated = new BlackboxHistoryIndexDocument
            {
                GeneratedAtUtc = DateTimeOffset.UtcNow,
                SourceRunIds = sourceRunIds,
                Entries = BlackboxHistoryPaging.Order(entries).ToArray(),
                Warnings = index.Warnings.Where(warning =>
                    !string.Equals(warning.RunId, result.RunId, StringComparison.OrdinalIgnoreCase)).ToArray()
            };
            await WriteHistoryIndexAsync(updated, cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref _historyIndexDirty, 0);
        }
        catch (OperationCanceledException)
        {
            Volatile.Write(ref _historyIndexDirty, 1);
        }
        catch
        {
            // The index is a disposable acceleration structure. Evidence writes
            // remain authoritative and must not fail because the index did.
            Volatile.Write(ref _historyIndexDirty, 1);
        }
        finally
        {
            if (entered) _historyIndexGate.Release();
        }
    }

    private async Task WriteHistoryIndexAsync(
        BlackboxHistoryIndexDocument index,
        CancellationToken cancellationToken) =>
        await _files.WriteAtomicAsync(
            HistoryIndexPath(),
            JsonSerializer.Serialize(index, JsonOptions),
            cancellationToken).ConfigureAwait(false);

    private void ValidateHistoryIndex(BlackboxHistoryIndexDocument index)
    {
        if (index.SchemaVersion != PersistenceSchema.CurrentVersion)
            throw new InvalidDataException("History index schema is unsupported.");
        if (index.SourceRunIds.Any(id => !IsSafeRunId(id)) ||
            index.SourceRunIds.Distinct(StringComparer.OrdinalIgnoreCase).Count() != index.SourceRunIds.Count)
            throw new InvalidDataException("History index source ids are invalid.");
        if (index.Entries.Any(entry =>
                !IsSafeRunId(entry.RunId) ||
                string.IsNullOrWhiteSpace(entry.ScenarioId) ||
                !index.SourceRunIds.Contains(entry.RunId, StringComparer.OrdinalIgnoreCase)) ||
            index.Entries.Select(entry => entry.RunId).Distinct(StringComparer.OrdinalIgnoreCase).Count() != index.Entries.Count)
            throw new InvalidDataException("History index entries are invalid.");

        var currentRunIds = EnumerateSafeRunIds();
        if (!currentRunIds.SequenceEqual(
                index.SourceRunIds.OrderBy(id => id, StringComparer.Ordinal),
                StringComparer.Ordinal))
            throw new InvalidDataException("History index is stale.");
    }

    private static bool TryAcceptHistoryRun(
        BlackboxRunResult? run,
        string runId,
        ICollection<BlackboxHistoryWarning> warnings,
        out BlackboxRunResult? accepted)
    {
        accepted = null;
        if (run is null)
        {
            warnings.Add(new BlackboxHistoryWarning(
                "RUN_EVIDENCE_INCOMPLETE",
                runId,
                "RESULT_MISSING_OR_INVALID",
                "运行目录缺少可验证的 result.json，已从正常历史中隔离。"));
            return false;
        }
        if (run.State == BlackboxRunState.ERROR &&
            string.Equals(run.ObservedCode, "FINAL_EVIDENCE_NOT_COMMITTED", StringComparison.Ordinal))
        {
            warnings.Add(new BlackboxHistoryWarning(
                "RUN_FINAL_EVIDENCE_NOT_COMMITTED",
                runId,
                "FINAL_COMMIT_MISSING_OR_TAMPERED",
                "最终黑盒证据缺少匹配提交标记，已从正常历史中隔离。"));
            return false;
        }
        if (run.State == BlackboxRunState.ERROR &&
            string.Equals(run.ObservedCode, "PERSISTENCE_SCHEMA_UNSUPPORTED", StringComparison.Ordinal))
        {
            warnings.Add(new BlackboxHistoryWarning(
                "RUN_PERSISTENCE_SCHEMA_UNSUPPORTED",
                runId,
                "UNKNOWN_FUTURE_SCHEMA",
                "黑盒证据使用未知未来格式，已保持原文件并从正常历史中隔离。"));
            return false;
        }

        accepted = run;
        return true;
    }

    private static BlackboxHistoryIndexEntry ToHistoryIndexEntry(BlackboxRunResult run) =>
        new(run.RunId, run.ScenarioId, run.State, run.StartedAtUtc.ToUniversalTime());

    private IReadOnlyList<string> EnumerateSafeRunIds() =>
        Directory.Exists(RunsDirectory())
            ? Directory.EnumerateDirectories(RunsDirectory())
                .Select(Path.GetFileName)
                .Where(IsSafeRunId)
                .Cast<string>()
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToArray()
            : [];

    public string GetPublicPath(string runId, string fileName)
    {
        ValidateRunId(runId);
        var normalized = fileName.Replace('\\', '/').TrimStart('/');
        if (normalized is not ("result.json" or "events.jsonl" or "final.commit"))
            throw new ArgumentException("Evidence file is not public.", nameof(fileName));
        return $"/runtime/blackbox-runs/runs/{Uri.EscapeDataString(runId)}/{normalized}";
    }

    private async Task RecoverInterruptedRunsAsync(CancellationToken cancellationToken)
    {
        foreach (var directory in Directory.EnumerateDirectories(RunsDirectory()))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var runId = Path.GetFileName(directory);
            if (!IsSafeRunId(runId) || File.Exists(FinalCommitPath(runId))) continue;

            await WithLockAsync(runId, async () =>
            {
                if (File.Exists(FinalCommitPath(runId)) || !File.Exists(ResultPath(runId))) return;

                BlackboxRunResult? run;
                try
                {
                    run = await ReadResultFileAsync(ResultPath(runId), cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { throw; }
                catch (UnsupportedPersistenceSchemaException)
                {
                    // Unknown future evidence is read-only and isolated. Recovery
                    // must never rewrite it using guessed semantics.
                    return;
                }
                catch
                {
                    // Corrupt or truncated result evidence remains quarantined. It
                    // cannot safely be reconstructed into a factual run result.
                    return;
                }

                if (run is null || !string.Equals(run.RunId, runId, StringComparison.Ordinal)) return;
                var resumableRecovery = run.State == BlackboxRunState.INTERRUPTED &&
                    string.Equals(run.ObservedCode, "RUN_INTERRUPTED_BY_PROCESS_EXIT", StringComparison.Ordinal);
                if (run.State.IsTerminal() && !resumableRecovery) return;

                var now = DateTimeOffset.UtcNow;
                var endedAt = now < run.StartedAtUtc ? run.StartedAtUtc : now;
                run.State = BlackboxRunState.INTERRUPTED;
                run.ObservedCode = "RUN_INTERRUPTED_BY_PROCESS_EXIT";
                run.ErrorCode = "RUN_INTERRUPTED_BY_PROCESS_EXIT";
                run.ErrorMessage = null;
                run.Message = "进程退出导致运行中断；恢复未访问目标、未补跑且未自动重试。";
                run.EndedAtUtc = endedAt;
                run.DurationMs = Math.Max(0, (long)(endedAt - run.StartedAtUtc).TotalMilliseconds);
                run.EvidenceIntegrity = null;

                var commit = await CommitFinalCoreAsync(
                    run,
                    new BlackboxRunEvent(
                        endedAt,
                        "run.completed",
                        State: BlackboxRunState.INTERRUPTED,
                        Code: run.ObservedCode,
                        Message: run.Message),
                    cancellationToken).ConfigureAwait(false);
                if (!commit.Committed)
                    throw new IOException($"Interrupted run recovery failed: {commit.FailureReason}");
            }, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<BlackboxRunResult> VerifyCommitAsync(BlackboxRunResult result, CancellationToken cancellationToken)
    {
        var markerPath = FinalCommitPath(result.RunId);
        try
        {
            using var markerDocument = JsonDocument.Parse(await File.ReadAllTextAsync(markerPath, cancellationToken).ConfigureAwait(false));
            var root = markerDocument.RootElement;
            PersistenceSchema.IsLegacyUnversioned(root);
            var markerId = root.TryGetProperty("id", out var id) ? id.GetString() : null;
            var resultSha = root.TryGetProperty("result_sha256", out var r) ? r.GetString() : null;
            var eventsSha = root.TryGetProperty("events_sha256", out var e) ? e.GetString() : null;
            if (!string.Equals(markerId, result.FinalCommitId, StringComparison.Ordinal) ||
                !string.Equals(resultSha, ComputeSha256(ResultPath(result.RunId)), StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(eventsSha, ComputeSha256(EventsPath(result.RunId)), StringComparison.OrdinalIgnoreCase))
                return Uncommitted(result.RunId);

            if (!await HasMatchingCompletionEventAsync(
                    EventsPath(result.RunId),
                    result.FinalCommitId!,
                    cancellationToken).ConfigureAwait(false))
                return Uncommitted(result.RunId);
            result.EvidenceIntegrity = BlackboxEvidenceIntegrityStates.Verified;
            return result;
        }
        catch (OperationCanceledException) { throw; }
        catch (UnsupportedPersistenceSchemaException)
        {
            return UnsupportedSchema(result.RunId);
        }
        catch
        {
            return Uncommitted(result.RunId);
        }
    }

    private static async Task<bool> HasMatchingCompletionEventAsync(
        string path,
        string finalCommitId,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 16 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            using var reader = new StreamReader(stream, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
            var matched = false;
            while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                using (var document = JsonDocument.Parse(line))
                    PersistenceSchema.IsLegacyUnversioned(document.RootElement);
                var runEvent = JsonSerializer.Deserialize<BlackboxRunEvent>(line, EventJsonOptions);
                if (runEvent is null) return false;
                if (string.Equals(runEvent.Type, "run.completed", StringComparison.Ordinal) &&
                    string.Equals(runEvent.FinalCommitId, finalCommitId, StringComparison.Ordinal))
                    matched = true;
            }
            return matched;
        }
        catch (OperationCanceledException) { throw; }
        catch (UnsupportedPersistenceSchemaException) { throw; }
        catch
        {
            return false;
        }
    }

    private async Task<T> WithLockAsync<T>(string runId, Func<Task<T>> action, CancellationToken cancellationToken)
    {
        var runLock = RentRunLock(runId);
        try
        {
            await runLock.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try { return await action().ConfigureAwait(false); }
            finally { runLock.Gate.Release(); }
        }
        finally
        {
            ReturnRunLock(runId, runLock);
        }
    }

    private async Task WithLockAsync(string runId, Func<Task> action, CancellationToken cancellationToken)
    {
        var runLock = RentRunLock(runId);
        try
        {
            await runLock.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try { await action().ConfigureAwait(false); }
            finally { runLock.Gate.Release(); }
        }
        finally
        {
            ReturnRunLock(runId, runLock);
        }
    }

    private RunLock RentRunLock(string runId)
    {
        while (true)
        {
            var runLock = _locks.GetOrAdd(runId, _ => new RunLock());
            lock (runLock.Sync)
            {
                if (runLock.Retired) continue;
                runLock.Users++;
                return runLock;
            }
        }
    }

    private void ReturnRunLock(string runId, RunLock runLock)
    {
        lock (runLock.Sync)
        {
            runLock.Users--;
            if (runLock.Users != 0) return;
            runLock.Retired = true;
            _locks.TryRemove(new KeyValuePair<string, RunLock>(runId, runLock));
        }
        runLock.Gate.Dispose();
    }

    private async Task AppendEventCoreAsync(string runId, BlackboxRunEvent runEvent, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(RunDirectory(runId));
        var json = JsonSerializer.Serialize(
            runEvent with { SchemaVersion = PersistenceSchema.CurrentVersion },
            EventJsonOptions);
        await _files.AppendJsonLineAtomicAsync(EventsPath(runId), json, cancellationToken).ConfigureAwait(false);
    }

    private async Task WriteResultCoreAsync(BlackboxRunResult result, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(RunDirectory(result.RunId));
        result.SchemaVersion = PersistenceSchema.CurrentVersion;
        result.Evidence = BuildEvidence(result.RunId);
        var json = JsonSerializer.Serialize(result, JsonOptions);
        await _files.WriteAtomicAsync(ResultPath(result.RunId), json, cancellationToken).ConfigureAwait(false);
    }

    private async Task<BlackboxFinalCommitResult> CommitFinalCoreAsync(
        BlackboxRunResult result,
        BlackboxRunEvent completionEvent,
        CancellationToken cancellationToken)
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
            schema_version = PersistenceSchema.CurrentVersion,
            id = commitId,
            result_sha256 = ComputeSha256(resultPath),
            events_sha256 = ComputeSha256(eventsPath)
        };
        await _files.WriteAtomicAsync(
            FinalCommitPath(result.RunId),
            JsonSerializer.Serialize(marker, JsonOptions),
            cancellationToken).ConfigureAwait(false);
        return new BlackboxFinalCommitResult(true);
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
    private string HistoryIndexPath() => Path.Combine(_rootDirectory, "history-index.v1.json");

    private bool IsCommitted(string runId) => File.Exists(FinalCommitPath(runId));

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

    private static BlackboxRunResult UnsupportedSchema(string runId) => new()
    {
        RunId = runId,
        State = BlackboxRunState.ERROR,
        ObservedCode = "PERSISTENCE_SCHEMA_UNSUPPORTED",
        ErrorCode = "PERSISTENCE_SCHEMA_UNSUPPORTED",
        EvidenceIntegrity = BlackboxEvidenceIntegrityStates.Failed,
        Message = "黑盒证据使用未知未来格式；已保持原文件并隔离，不能判定为通过。"
    };

    private static async Task<BlackboxRunResult?> ReadResultFileAsync(
        string path,
        CancellationToken cancellationToken)
    {
        // Readers are polled immediately after a run starts while the runner
        // may atomically replace result.json.  Share read/write/delete so a
        // concurrent File.Move does not surface as UnauthorizedAccessException
        // and turn an otherwise valid run into a runner error on Windows.
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 16 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        var bytes = buffer.ToArray();
        using var document = JsonDocument.Parse(bytes);
        var root = document.RootElement;
        var schemaVersion = PersistenceSchema.IsLegacyUnversioned(root)
            ? 1
            : root.GetProperty("schema_version").GetInt32();
        var result = JsonSerializer.Deserialize<BlackboxRunResult>(bytes, JsonOptions);
        if (result is null) return null;
        result.SchemaVersion = schemaVersion;
        if (schemaVersion == 1 &&
            result.Provenance is not null &&
            root.TryGetProperty("provenance", out var provenance) &&
            provenance.ValueKind == JsonValueKind.Object)
        {
            if (!provenance.TryGetProperty("contract_id", out _))
                result.Provenance.ContractId = BlackboxRunProvenance.LegacyUnknownValue;
            if (!provenance.TryGetProperty("executor_source_commit", out _))
                result.Provenance.ExecutorSourceCommit = BlackboxRunProvenance.LegacyUnknownValue;
            if (!provenance.TryGetProperty("release_commit", out _))
                result.Provenance.ReleaseCommit = BlackboxRunProvenance.LegacyUnknownValue;
        }
        return result;
    }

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

    private sealed class RunLock
    {
        public object Sync { get; } = new();
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public int Users { get; set; }
        public bool Retired { get; set; }
    }
}
