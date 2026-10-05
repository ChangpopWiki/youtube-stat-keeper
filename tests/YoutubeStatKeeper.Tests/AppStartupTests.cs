using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Service;

namespace YoutubeStatKeeper.Tests;

public class AppStartupTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"ysk-startup-{Guid.NewGuid():N}");

    [Test]
    public async Task IsCollectNowRequested_Present_ReturnsTrue()
    {
        await Assert.That(AppStartup.IsCollectNowRequested(["--collect-now"])).IsTrue();
        await Assert.That(AppStartup.IsCollectNowRequested(["foo", "--collect-now"])).IsTrue();
        await Assert.That(AppStartup.IsCollectNowRequested(["--collect-now", "bar"])).IsTrue();
    }

    [Test]
    public async Task IsCollectNowRequested_AbsentOrDifferent_ReturnsFalse()
    {
        await Assert.That(AppStartup.IsCollectNowRequested([])).IsFalse();
        await Assert.That(AppStartup.IsCollectNowRequested(["--collect"])).IsFalse();
        await Assert.That(AppStartup.IsCollectNowRequested(["collect-now"])).IsFalse();
        await Assert.That(AppStartup.IsCollectNowRequested(["--collect-now=false"])).IsFalse();
    }

    [Test]
    public async Task IsAllowShrinkRequested_Present_ReturnsTrue()
    {
        await Assert.That(AppStartup.IsAllowShrinkRequested(["--allow-shrink"])).IsTrue();
        await Assert.That(AppStartup.IsAllowShrinkRequested(["--collect-now", "--allow-shrink"])).IsTrue();
        await Assert.That(AppStartup.AllowShrinkArg).IsEqualTo("--allow-shrink");
    }

    [Test]
    public async Task IsAllowShrinkRequested_AbsentOrDifferent_ReturnsFalse()
    {
        await Assert.That(AppStartup.IsAllowShrinkRequested([])).IsFalse();
        await Assert.That(AppStartup.IsAllowShrinkRequested(["--collect-now"])).IsFalse();
        await Assert.That(AppStartup.IsAllowShrinkRequested(["allow-shrink"])).IsFalse();
        await Assert.That(AppStartup.IsAllowShrinkRequested(["--allow-shrink=true"])).IsFalse();
    }

    [Test]
    public async Task InitializeDatabaseAsync_CreatesMissingDirectoryAndDatabase()
    {
        var dbPath = Path.Combine(_dir, "nested", "test.db");
        var connectionString = $"Data Source={dbPath}";

        await using var db = CreateDb(connectionString);
        await AppStartup.InitializeDatabaseAsync(connectionString, db, NullLogger.Instance);

        await Assert.That(Directory.Exists(Path.GetDirectoryName(dbPath)!)).IsTrue();
        await Assert.That(File.Exists(dbPath)).IsTrue();
    }

    [Test]
    public async Task InitializeDatabaseAsync_MemoryDataSource_DoesNotThrow()
    {
        const string connectionString = "Data Source=:memory:";

        // :memory:는 연결마다 별도 DB이므로, 연결을 열어 둔 채 유지해야 마이그레이션 결과가 보인다.
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();
        await using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await AppStartup.InitializeDatabaseAsync(connectionString, db, NullLogger.Instance);
    }

    [Test]
    public async Task InitializeDatabaseAsync_LegacyDatabaseWithoutMigrationHistory_Throws()
    {
        var dbPath = Path.Combine(_dir, "legacy.db");
        var connectionString = $"Data Source={dbPath}";
        Directory.CreateDirectory(_dir);

        await using (var db = CreateDb(connectionString))
        {
            await db.Database.ExecuteSqlRawAsync("""CREATE TABLE "videos" ("video_id" TEXT NOT NULL PRIMARY KEY);""");
        }

        await using (var db = CreateDb(connectionString))
        {
            await Assert.That(async () =>
                    await AppStartup.InitializeDatabaseAsync(connectionString, db, NullLogger.Instance))
                .Throws<InvalidOperationException>();
        }
    }

    [Test]
    public async Task InitializeDatabaseAsync_FreshDatabase_CreatesMigrationHistoryAndRunsTable()
    {
        var dbPath = Path.Combine(_dir, "fresh.db");
        var connectionString = $"Data Source={dbPath}";

        await using var db = CreateDb(connectionString);
        await AppStartup.InitializeDatabaseAsync(connectionString, db, NullLogger.Instance);

        var tables = await TableNamesAsync(db);
        await Assert.That(tables).Contains("__EFMigrationsHistory");
        await Assert.That(tables).Contains("collection_runs");
    }

    [Test]
    public async Task InitializeDatabaseAsync_LeftoverRunningRun_IsMarkedFailed()
    {
        var dbPath = Path.Combine(_dir, "leftover.db");
        var connectionString = $"Data Source={dbPath}";

        await using (var db = CreateDb(connectionString))
        {
            await AppStartup.InitializeDatabaseAsync(connectionString, db, NullLogger.Instance);
            db.CollectionRuns.Add(new CollectionRun
            {
                SnapshotDate = DateOnly.FromDateTime(DateTime.UtcNow),
                Trigger = CollectionRunTrigger.Scheduled,
                Status = CollectionRunStatus.Running,
                StartedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        await using (var db = CreateDb(connectionString))
        {
            await AppStartup.InitializeDatabaseAsync(connectionString, db, NullLogger.Instance);

            var run = await db.CollectionRuns.SingleAsync();
            await Assert.That(run.Status).IsEqualTo(CollectionRunStatus.Failed);
            await Assert.That(run.FinishedAt).IsNotNull();
            await Assert.That(run.Error).IsEqualTo("프로세스 종료로 중단됨");
        }
    }

    private static async Task<List<string>> TableNamesAsync(AppDbContext db) =>
        await db.Database
            .SqlQueryRaw<string>("""SELECT name AS "Value" FROM sqlite_master WHERE type = 'table'""")
            .ToListAsync();

    private static AppDbContext CreateDb(string connectionString) => new(
        new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connectionString)
            .Options);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }
}
