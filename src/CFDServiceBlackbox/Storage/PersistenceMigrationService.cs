using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CFDServiceBlackbox.Storage;

public sealed record PersistenceMigrationFileResult(
    string RelativePath,
    string Status,
    string? BackupPath = null,
    string? Error = null);

/// <summary>
/// Explicit, opt-in migration for mutable state roots only. Append-only ledgers
/// and final run evidence are deliberately outside this service and remain
/// compatible through their readers.
/// </summary>
public sealed class PersistenceMigrationService
{
    private static readonly string[] MutableStatePaths =
    [
        Path.Combine("schedules", "state.json"),
        Path.Combine("acceptance-batches", "state.json")
    ];

    private readonly string _runtimeRoot;
    private readonly IDurableEvidenceFileWriter _files;

    public PersistenceMigrationService(string runtimeRoot)
        : this(runtimeRoot, new DurableEvidenceFileWriter())
    {
    }

    internal PersistenceMigrationService(string runtimeRoot, IDurableEvidenceFileWriter files)
    {
        if (string.IsNullOrWhiteSpace(runtimeRoot))
            throw new ArgumentException("Runtime root is required.", nameof(runtimeRoot));
        _runtimeRoot = Path.GetFullPath(runtimeRoot);
        _files = files ?? throw new ArgumentNullException(nameof(files));
    }

    public async Task<IReadOnlyList<PersistenceMigrationFileResult>> MigrateAsync(
        bool dryRun,
        CancellationToken cancellationToken = default)
    {
        var results = new List<PersistenceMigrationFileResult>(MutableStatePaths.Length);
        foreach (var relativePath in MutableStatePaths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.Add(await MigrateFileAsync(relativePath, dryRun, cancellationToken).ConfigureAwait(false));
        }
        return results;
    }

    private async Task<PersistenceMigrationFileResult> MigrateFileAsync(
        string relativePath,
        bool dryRun,
        CancellationToken cancellationToken)
    {
        var path = Path.Combine(_runtimeRoot, relativePath);
        if (!File.Exists(path))
            return new PersistenceMigrationFileResult(ToPortablePath(relativePath), "NOT_FOUND");

        var original = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        JsonObject root;
        try
        {
            using var document = JsonDocument.Parse(original);
            if (!PersistenceSchema.IsLegacyUnversioned(document.RootElement))
                return new PersistenceMigrationFileResult(ToPortablePath(relativePath), "ALREADY_CURRENT");
            root = JsonNode.Parse(original)?.AsObject()
                ?? throw new InvalidDataException("Persisted JSON root must be an object.");
        }
        catch (UnsupportedPersistenceSchemaException ex)
        {
            return new PersistenceMigrationFileResult(ToPortablePath(relativePath), "UNSUPPORTED_SCHEMA", Error: ex.Message);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or InvalidOperationException)
        {
            return new PersistenceMigrationFileResult(ToPortablePath(relativePath), "INVALID", Error: ex.Message);
        }

        if (dryRun)
            return new PersistenceMigrationFileResult(ToPortablePath(relativePath), "WOULD_MIGRATE");

        var backup = path + ".schema-v0.backup";
        var replaced = false;
        try
        {
            if (File.Exists(backup))
            {
                var existingBackup = await File.ReadAllBytesAsync(backup, cancellationToken).ConfigureAwait(false);
                if (!existingBackup.AsSpan().SequenceEqual(original))
                    return new PersistenceMigrationFileResult(
                        ToPortablePath(relativePath),
                        "BACKUP_CONFLICT",
                        ToPortablePath(Path.GetRelativePath(_runtimeRoot, backup)),
                        "Existing migration backup does not match the current legacy file.");
            }
            else
            {
                await _files.WriteAtomicBytesAsync(backup, original, cancellationToken).ConfigureAwait(false);
            }

            root["schema_version"] = PersistenceSchema.CurrentVersion;
            var migrated = Encoding.UTF8.GetBytes(root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            await _files.WriteAtomicBytesAsync(path, migrated, cancellationToken).ConfigureAwait(false);
            replaced = true;

            using var verification = JsonDocument.Parse(await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false));
            PersistenceSchema.IsLegacyUnversioned(verification.RootElement);
            return new PersistenceMigrationFileResult(
                ToPortablePath(relativePath),
                "MIGRATED",
                ToPortablePath(Path.GetRelativePath(_runtimeRoot, backup)));
        }
        catch (OperationCanceledException) when (!replaced)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (replaced)
            {
                try { await _files.WriteAtomicBytesAsync(path, original, CancellationToken.None).ConfigureAwait(false); }
                catch (Exception rollbackError)
                {
                    return new PersistenceMigrationFileResult(
                        ToPortablePath(relativePath),
                        "ROLLBACK_FAILED",
                        ToPortablePath(Path.GetRelativePath(_runtimeRoot, backup)),
                        $"{ex.GetType().Name}; rollback: {rollbackError.GetType().Name}");
                }
            }
            return new PersistenceMigrationFileResult(
                ToPortablePath(relativePath),
                replaced ? "FAILED_ROLLED_BACK" : "FAILED",
                ToPortablePath(Path.GetRelativePath(_runtimeRoot, backup)),
                ex.GetType().Name);
        }
    }

    private static string ToPortablePath(string path) => path.Replace('\\', '/');
}
