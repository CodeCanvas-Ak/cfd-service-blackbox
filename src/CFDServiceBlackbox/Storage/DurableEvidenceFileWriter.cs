using System.Text;
using System.Text.Json;

namespace CFDServiceBlackbox.Storage;

internal interface IDurableEvidenceFileWriter
{
    Task WriteAtomicAsync(string destination, string content, CancellationToken cancellationToken);
    Task WriteAtomicBytesAsync(string destination, ReadOnlyMemory<byte> content, CancellationToken cancellationToken);
    Task AppendJsonLineAtomicAsync(string destination, string jsonLine, CancellationToken cancellationToken);
}

/// <summary>
/// Persists a complete replacement before publishing it at the destination.
/// The final commit marker is written through this same path, after result and
/// events have both been durably flushed.
/// </summary>
internal sealed class DurableEvidenceFileWriter : IDurableEvidenceFileWriter
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public async Task WriteAtomicAsync(
        string destination,
        string content,
        CancellationToken cancellationToken) =>
        await WriteAtomicBytesAsync(destination, Utf8.GetBytes(content), cancellationToken).ConfigureAwait(false);

    public async Task WriteAtomicBytesAsync(
        string destination,
        ReadOnlyMemory<byte> content,
        CancellationToken cancellationToken)
    {
        var temporary = destination + ".tmp." + Guid.NewGuid().ToString("N");
        try
        {
            await WriteThroughAsync(temporary, content, cancellationToken).ConfigureAwait(false);
            await MoveWithRetryAsync(temporary, destination, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            TryDeleteTemporary(temporary);
        }
    }

    public async Task AppendJsonLineAtomicAsync(
        string destination,
        string jsonLine,
        CancellationToken cancellationToken)
    {
        // Parse the new event before touching the current file.
        using (JsonDocument.Parse(jsonLine)) { }

        var existing = File.Exists(destination)
            ? await File.ReadAllTextAsync(destination, Utf8, cancellationToken).ConfigureAwait(false)
            : string.Empty;
        var normalized = NormalizeJsonLines(existing);
        var replacement = normalized.Length == 0
            ? jsonLine + "\n"
            : normalized + jsonLine + "\n";
        await WriteAtomicAsync(destination, replacement, cancellationToken).ConfigureAwait(false);
    }

    private static string NormalizeJsonLines(string content)
    {
        if (content.Length == 0) return string.Empty;

        var lines = content.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var complete = new List<string>(lines.Length);
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                using var _ = JsonDocument.Parse(line);
                complete.Add(line);
            }
            catch (JsonException) when (index == lines.Length - 1)
            {
                // A process can leave only the last JSONL record incomplete.
                // Drop that fragment before appending the recovery event.
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("events.jsonl contains a malformed non-final record.", ex);
            }
        }

        return complete.Count == 0 ? string.Empty : string.Join('\n', complete) + "\n";
    }

    private static async Task WriteThroughAsync(
        string path,
        ReadOnlyMemory<byte> content,
        CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 16 * 1024,
            FileOptions.Asynchronous | FileOptions.WriteThrough);
        await stream.WriteAsync(content, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        stream.Flush(flushToDisk: true);
    }

    private static async Task MoveWithRetryAsync(
        string source,
        string destination,
        CancellationToken cancellationToken)
    {
        const int maximumAttempts = 5;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(source, destination, overwrite: true);
                return;
            }
            catch (IOException) when (attempt < maximumAttempts)
            {
            }
            catch (UnauthorizedAccessException) when (attempt < maximumAttempts)
            {
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50 * attempt), cancellationToken).ConfigureAwait(false);
        }
    }

    private static void TryDeleteTemporary(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // A failed cleanup must not hide the original durability failure.
        }
    }
}
