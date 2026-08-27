using CFDServiceBlackbox.Infrastructure;

namespace CFDServiceBlackbox.Tests;

public sealed class RuntimeRootProcessLockTests
{
    [Fact]
    public void Same_runtime_root_allows_only_one_process_owner_without_writing_runtime()
    {
        var root = Path.Combine(Path.GetTempPath(), "cfd-runtime-lock-tests", Guid.NewGuid().ToString("N"));

        using var first = RuntimeRootProcessLock.TryAcquire(root);
        using var second = RuntimeRootProcessLock.TryAcquire(root);

        Assert.True(first.Acquired);
        Assert.False(second.Acquired);
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public void Releasing_owner_allows_next_process_owner()
    {
        var root = Path.Combine(Path.GetTempPath(), "cfd-runtime-lock-tests", Guid.NewGuid().ToString("N"));
        using (var first = RuntimeRootProcessLock.TryAcquire(root))
            Assert.True(first.Acquired);

        using var next = RuntimeRootProcessLock.TryAcquire(root, TimeSpan.FromSeconds(1));

        Assert.True(next.Acquired);
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public void Mutex_name_is_stable_and_does_not_disclose_runtime_path()
    {
        var root = Path.Combine(Path.GetTempPath(), "sensitive-device-alias", "blackbox-runs");

        var first = RuntimeRootProcessLock.BuildMutexName(root);
        var second = RuntimeRootProcessLock.BuildMutexName(root + Path.DirectorySeparatorChar);

        Assert.Equal(first, second);
        Assert.DoesNotContain("sensitive-device-alias", first, StringComparison.OrdinalIgnoreCase);
    }
}
