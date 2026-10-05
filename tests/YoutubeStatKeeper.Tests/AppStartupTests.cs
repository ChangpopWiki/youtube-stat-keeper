using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using YoutubeStatKeeper.Core.Data;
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

        await using var db = CreateDb(connectionString);
        await AppStartup.InitializeDatabaseAsync(connectionString, db, NullLogger.Instance);
    }

    [Test]
    public async Task InitializeDatabaseAsync_ExistingDatabaseWithoutIndexes_AddsMissingIndexes()
    {
        var dbPath = Path.Combine(_dir, "upgrade.db");
        var connectionString = $"Data Source={dbPath}";

        await using (var db = CreateDb(connectionString))
        {
            await AppStartup.InitializeDatabaseAsync(connectionString, db, NullLogger.Instance);
            await Assert.That(await IndexNamesAsync(db)).Contains("IX_video_stats_daily_snapshot_date");

            // 이미 만들어진 DB를 흉내 내어 인덱스를 지운 뒤 다시 초기화한다.
            await db.Database.ExecuteSqlRawAsync("""DROP INDEX "IX_video_stats_daily_snapshot_date";""");
            await db.Database.ExecuteSqlRawAsync("""DROP INDEX "IX_channel_stats_daily_snapshot_date";""");
        }

        await using (var db = CreateDb(connectionString))
        {
            await AppStartup.InitializeDatabaseAsync(connectionString, db, NullLogger.Instance);

            var indexes = await IndexNamesAsync(db);
            await Assert.That(indexes).Contains("IX_video_stats_daily_snapshot_date");
            await Assert.That(indexes).Contains("IX_channel_stats_daily_snapshot_date");
        }
    }

    private static async Task<List<string>> IndexNamesAsync(AppDbContext db) =>
        await db.Database
            .SqlQueryRaw<string>("""SELECT name AS "Value" FROM sqlite_master WHERE type = 'index'""")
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
