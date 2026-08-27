using System.Text.Json;

namespace CFDServiceBlackbox.Tests;

public sealed class PersistenceMigrationTests
{
    [Fact]
    public async Task Mutable_state_migration_supports_dry_run_backup_and_idempotence()
    {
        var root = NewTempRoot();
        try
        {
            var schedulePath = Path.Combine(root, "schedules", "state.json");
            var acceptancePath = Path.Combine(root, "acceptance-batches", "state.json");
            Directory.CreateDirectory(Path.GetDirectoryName(schedulePath)!);
            Directory.CreateDirectory(Path.GetDirectoryName(acceptancePath)!);
            const string legacySchedule = "{\"configuration\":null}";
            const string legacyAcceptance = "{\"batches\":[]}";
            await File.WriteAllTextAsync(schedulePath, legacySchedule);
            await File.WriteAllTextAsync(acceptancePath, legacyAcceptance);
            var migration = new PersistenceMigrationService(root);

            var dryRun = await migration.MigrateAsync(dryRun: true);

            Assert.All(dryRun, item => Assert.Equal("WOULD_MIGRATE", item.Status));
            Assert.Equal(legacySchedule, await File.ReadAllTextAsync(schedulePath));
            Assert.False(File.Exists(schedulePath + ".schema-v0.backup"));

            var migrated = await migration.MigrateAsync(dryRun: false);

            Assert.All(migrated, item => Assert.Equal("MIGRATED", item.Status));
            Assert.Equal(legacySchedule, await File.ReadAllTextAsync(schedulePath + ".schema-v0.backup"));
            Assert.Equal(legacyAcceptance, await File.ReadAllTextAsync(acceptancePath + ".schema-v0.backup"));
            using (var schedule = JsonDocument.Parse(await File.ReadAllTextAsync(schedulePath)))
                Assert.Equal(PersistenceSchema.CurrentVersion, schedule.RootElement.GetProperty("schema_version").GetInt32());
            using (var acceptance = JsonDocument.Parse(await File.ReadAllTextAsync(acceptancePath)))
                Assert.Equal(PersistenceSchema.CurrentVersion, acceptance.RootElement.GetProperty("schema_version").GetInt32());

            var repeated = await migration.MigrateAsync(dryRun: false);
            Assert.All(repeated, item => Assert.Equal("ALREADY_CURRENT", item.Status));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Migration_fails_closed_on_future_schema_without_modifying_it()
    {
        var root = NewTempRoot();
        try
        {
            var statePath = Path.Combine(root, "schedules", "state.json");
            Directory.CreateDirectory(Path.GetDirectoryName(statePath)!);
            var future = $"{{\"schema_version\":{PersistenceSchema.CurrentVersion + 1},\"configuration\":null}}";
            await File.WriteAllTextAsync(statePath, future);

            var results = await new PersistenceMigrationService(root).MigrateAsync(dryRun: false);

            Assert.Equal("UNSUPPORTED_SCHEMA", results.Single(item => item.RelativePath == "schedules/state.json").Status);
            Assert.Equal("NOT_FOUND", results.Single(item => item.RelativePath == "acceptance-batches/state.json").Status);
            Assert.Equal(future, await File.ReadAllTextAsync(statePath));
            Assert.False(File.Exists(statePath + ".schema-v0.backup"));
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "cfd-persistence-migration-tests", Guid.NewGuid().ToString("N"));

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch { }
    }
}
