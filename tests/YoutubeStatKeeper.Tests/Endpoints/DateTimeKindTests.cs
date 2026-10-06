using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;

namespace YoutubeStatKeeper.Tests.Endpoints;

public class DateTimeKindTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"ysk-kind-{Guid.NewGuid():N}.db");

    private AppDbContext CreateDb() => new(
        new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_path}").Options);

    [Test]
    public async Task ReadBack_DateTimes_AreUtcKind()
    {
        await using (var db = CreateDb())
        {
            await db.Database.MigrateAsync();
            db.Videos.Add(new Video
            {
                VideoId = "v1",
                Metadata = new VideoMetadata("Title", "c1", "Ch", new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc), 0),
                UpdatedAt = new DateTime(2026, 10, 5, 0, 0, 0, DateTimeKind.Utc),
            });
            await db.SaveChangesAsync();
        }

        await using (var db = CreateDb())
        {
            var v = await db.Videos.AsNoTracking().SingleAsync();
            await Assert.That(v.UpdatedAt.Kind).IsEqualTo(DateTimeKind.Utc);
            await Assert.That(v.Metadata.PublishedAt!.Value.Kind).IsEqualTo(DateTimeKind.Utc);
            await Assert.That(v.Metadata.PublishedAt).IsEqualTo(new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc));
            await Assert.That(v.Metadata.ScheduledStartAt).IsNull();
        }
    }

    public void Dispose()
    {
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" })
            if (File.Exists(f)) File.Delete(f);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    }
}
