using CFDServiceBlackbox.StatusPortal;
using Xunit;

namespace CFDServiceBlackbox.StatusPortal.Tests;

public sealed class StatusPortalSnapshotServiceTests
{
    [Fact]
    public async Task Snapshot_is_cached_for_thirty_seconds()
    {
        var clock = new MutableClock(DateTimeOffset.Parse("2026-09-07T01:00:00Z"));
        var source = new CountingSource(TestSource.Create());
        var service = new StatusPortalSnapshotService(source, new StatusSnapshotAggregator(clock), clock);

        await service.GetAsync(default);
        clock.Advance(TimeSpan.FromSeconds(29));
        await service.GetAsync(default);

        Assert.Equal(1, source.CallCount);

        clock.Advance(TimeSpan.FromSeconds(1));
        await service.GetAsync(default);
        Assert.Equal(2, source.CallCount);
    }

    [Fact]
    public async Task Snapshot_is_not_cached_while_any_public_check_is_checking()
    {
        var clock = new MutableClock(DateTimeOffset.Parse("2026-09-07T01:00:00Z"));
        var active = new RunnerRunSource
        {
            RunId = "run-active",
            ScenarioId = "service.blackbox.full-check-suite.v1",
            State = "RUNNING",
            StartedAtUtc = clock.GetUtcNow(),
            Steps = [new RunnerStepSource { CaseId = "CC1-FIRST", State = "RUNNING" }],
            Provenance = new RunnerProvenanceSource { RunOrigin = "MANUAL" }
        };
        var source = new CountingSource(TestSource.Create() with { ActiveRun = active });
        var service = new StatusPortalSnapshotService(source, new StatusSnapshotAggregator(clock), clock);

        await service.GetAsync(default);
        await service.GetAsync(default);

        Assert.Equal(2, source.CallCount);
    }

    [Fact]
    public async Task Source_failure_fails_closed_to_unknown_without_leaking_exception()
    {
        var clock = new MutableClock(DateTimeOffset.Parse("2026-09-07T01:00:00Z"));
        var source = new CountingSource(TestSource.Create());
        var service = new StatusPortalSnapshotService(source, new StatusSnapshotAggregator(clock), clock);
        await service.GetAsync(default);
        source.Fail = true;
        clock.Advance(TimeSpan.FromSeconds(30));

        var result = await service.GetAsync(default);

        Assert.Equal(PublicStatusState.UNKNOWN, result.State);
        Assert.False(result.SourceAvailable);
        Assert.NotNull(result.SourceDataAtUtc);
        Assert.All(result.Checks, check => Assert.Equal(PublicStatusState.UNKNOWN, check.State));
        Assert.DoesNotContain("secret", result.Summary, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class CountingSource(RunnerSourceSnapshot snapshot) : IRunnerSnapshotSource
    {
        public int CallCount { get; private set; }
        public bool Fail { get; set; }

        public Task<RunnerSourceSnapshot> ReadAsync(CancellationToken cancellationToken)
        {
            CallCount++;
            return Fail
                ? Task.FromException<RunnerSourceSnapshot>(new InvalidOperationException("secret upstream path"))
                : Task.FromResult(snapshot);
        }
    }

    private sealed class MutableClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan duration) => now = now.Add(duration);
    }
}
