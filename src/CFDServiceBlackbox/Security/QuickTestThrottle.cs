namespace CFDServiceBlackbox.Security;

public sealed record QuickTestAdmission(bool Allowed, int RetryAfterSeconds);

/// <summary>
/// Host-local admission control for the fixed one-click full check.
/// The control plane is loopback-only, so a single host-wide cooldown is more
/// truthful than trying to infer user identity from a client address.
/// </summary>
public sealed class QuickTestThrottle(TimeProvider clock)
{
    public static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(5);

    private readonly object gate = new();
    private DateTimeOffset? lastAcceptedAtUtc;
    private bool reservationActive;

    public QuickTestAdmission TryReserve()
    {
        lock (gate)
        {
            var now = clock.GetUtcNow();
            if (reservationActive)
                return new(false, 1);

            if (lastAcceptedAtUtc is { } acceptedAt)
            {
                var remaining = Cooldown - (now - acceptedAt);
                if (remaining > TimeSpan.Zero)
                    return new(false, Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds)));
            }

            reservationActive = true;
            return new(true, 0);
        }
    }

    public QuickTestAdmission GetStatus()
    {
        lock (gate)
        {
            var now = clock.GetUtcNow();
            if (reservationActive)
                return new(false, 1);

            if (lastAcceptedAtUtc is { } acceptedAt)
            {
                var remaining = Cooldown - (now - acceptedAt);
                if (remaining > TimeSpan.Zero)
                    return new(false, Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds)));
            }

            return new(true, 0);
        }
    }

    public void Commit()
    {
        lock (gate)
        {
            reservationActive = false;
            lastAcceptedAtUtc = clock.GetUtcNow();
        }
    }

    public void Release()
    {
        lock (gate)
            reservationActive = false;
    }
}
