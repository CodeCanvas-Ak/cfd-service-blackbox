using CFDServiceBlackbox.Security;

namespace CFDServiceBlackbox.Tests;

public sealed class PersistentAiApiKeyStoreTests
{
    [Fact]
    public void Set_replaces_the_encrypted_file_atomically_and_round_trips_after_restart()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var root = Path.Combine(Path.GetTempPath(), "cfd-blackbox-api-key-tests", Guid.NewGuid().ToString("N"));
        try
        {
            using (var first = new PersistentAiApiKeyStore(root))
            {
                first.Set("test-key-one");
                first.Set("test-key-two");
                Assert.True(first.TryGet(out var current));
                Assert.Equal("test-key-two", current);
            }

            using var restarted = new PersistentAiApiKeyStore(root);
            Assert.True(restarted.TryGet(out var restored));
            Assert.Equal("test-key-two", restored);
            Assert.Single(Directory.EnumerateFiles(root, "ai-credentials.dpapi"));
            Assert.Empty(Directory.EnumerateFiles(root, "ai-credentials.dpapi.tmp-*"));
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
            catch { }
        }
    }

    [Fact]
    public void Clear_removes_persisted_key_and_corrupt_storage_fails_closed()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var root = Path.Combine(Path.GetTempPath(), "cfd-blackbox-api-key-tests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(root, "ai-credentials.dpapi");
        try
        {
            using (var store = new PersistentAiApiKeyStore(root))
            {
                store.Set("fixture-value-to-clear");
                store.Clear();
                Assert.False(store.HasKey);
                Assert.False(File.Exists(path));
            }

            Directory.CreateDirectory(root);
            File.WriteAllBytes(path, [1, 2, 3, 4, 5]);
            using var corrupted = new PersistentAiApiKeyStore(root);
            Assert.False(corrupted.HasKey);
            Assert.False(corrupted.TryGet(out _));
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
            catch { }
        }
    }

    [Fact]
    public void Provider_keys_round_trip_independently()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var root = Path.Combine(Path.GetTempPath(), "cfd-blackbox-api-key-tests", Guid.NewGuid().ToString("N"));
        try
        {
            using (var first = new PersistentAiApiKeyStore(root))
            {
                first.Set("openai-fixture");
                first.SetFor(AiApiKeyProvider.DeepSeek, "deepseek-fixture");
                Assert.True(first.TryGet(out var openAi));
                Assert.True(first.TryGetFor(AiApiKeyProvider.DeepSeek, out var deepSeek));
                Assert.Equal("openai-fixture", openAi);
                Assert.Equal("deepseek-fixture", deepSeek);
            }

            using var restarted = new PersistentAiApiKeyStore(root);
            Assert.True(restarted.TryGet(out var restoredOpenAi));
            Assert.True(restarted.TryGetFor(AiApiKeyProvider.DeepSeek, out var restoredDeepSeek));
            Assert.Equal("openai-fixture", restoredOpenAi);
            Assert.Equal("deepseek-fixture", restoredDeepSeek);
            Assert.True(File.Exists(Path.Combine(root, "ai-credentials.dpapi")));
            Assert.True(File.Exists(Path.Combine(root, "ai-credentials-deepseek.dpapi")));
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
            catch { }
        }
    }

    [Fact]
    public void Persisted_file_does_not_contain_plaintext_key()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var root = Path.Combine(Path.GetTempPath(), "cfd-blackbox-api-key-tests", Guid.NewGuid().ToString("N"));
        const string fixtureValue = "plain-text-must-not-land-on-disk";
        try
        {
            using var store = new PersistentAiApiKeyStore(root);
            store.Set(fixtureValue);
            var bytes = File.ReadAllBytes(Path.Combine(root, "ai-credentials.dpapi"));
            var persisted = System.Text.Encoding.UTF8.GetString(bytes);
            Assert.DoesNotContain(fixtureValue, persisted, StringComparison.Ordinal);
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
            catch { }
        }
    }
}
