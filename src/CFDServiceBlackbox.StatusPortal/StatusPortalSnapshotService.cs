namespace CFDServiceBlackbox.StatusPortal;

public sealed class StatusPortalSnapshotService(
    IRunnerSnapshotSource source,
    StatusSnapshotAggregator aggregator,
    TimeProvider clock)
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(30);
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private CacheEntry? _cache;

    public async Task<StatusOverview> GetAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var current = Volatile.Read(ref _cache);
        if (current is not null && current.ExpiresAtUtc > now) return current.Snapshot;

        await _refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            now = clock.GetUtcNow();
            current = _cache;
            if (current is not null && current.ExpiresAtUtc > now) return current.Snapshot;

            StatusOverview snapshot;
            try
            {
                snapshot = aggregator.Aggregate(await source.ReadAsync(cancellationToken).ConfigureAwait(false));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                snapshot = aggregator.SourceUnavailable(current?.Snapshot, now);
            }

            _cache = snapshot.Checks.Any(check => check.State == PublicStatusState.CHECKING)
                ? null
                : new CacheEntry(snapshot, now.Add(CacheDuration));
            return snapshot;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private sealed record CacheEntry(StatusOverview Snapshot, DateTimeOffset ExpiresAtUtc);
}
