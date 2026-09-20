using CFDServiceBlackbox.Security;

namespace CFDServiceBlackbox.Tests;

public sealed class QuickTestThrottleTests
{
    [Fact]
    public void Allows_one_reservation_and_blocks_until_release_or_commit()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.Parse("2026-09-20T00:00:00Z"));
        var throttle = new QuickTestThrottle(clock);

        Assert.True(throttle.TryReserve().Allowed);
        Assert.False(throttle.TryReserve().Allowed);

        throttle.Release();
        Assert.True(throttle.TryReserve().Allowed);
    }

    [Fact]
    public void Commit_starts_five_minute_cooldown_and_time_progress_expires_it()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.Parse("2026-09-20T00:00:00Z"));
        var throttle = new QuickTestThrottle(clock);

        Assert.True(throttle.TryReserve().Allowed);
        throttle.Commit();

        var blocked = throttle.TryReserve();
        Assert.False(blocked.Allowed);
        Assert.Equal(300, blocked.RetryAfterSeconds);

        clock.Advance(TimeSpan.FromMinutes(4).Add(TimeSpan.FromSeconds(59)));
        Assert.False(throttle.TryReserve().Allowed);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(throttle.TryReserve().Allowed);
    }

    [Fact]
    public void Status_exposes_the_same_cooldown_without_reserving_a_second_run()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.Parse("2026-09-20T00:00:00Z"));
        var throttle = new QuickTestThrottle(clock);

        Assert.Equal(new QuickTestAdmission(true, 0), throttle.GetStatus());

        Assert.True(throttle.TryReserve().Allowed);
        Assert.Equal(new QuickTestAdmission(false, 1), throttle.GetStatus());
        throttle.Commit();

        Assert.Equal(new QuickTestAdmission(false, 300), throttle.GetStatus());
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(new QuickTestAdmission(true, 0), throttle.GetStatus());
    }

    private sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset current = now;
        public override DateTimeOffset GetUtcNow() => current;
        public void Advance(TimeSpan amount) => current = current.Add(amount);
    }
}
