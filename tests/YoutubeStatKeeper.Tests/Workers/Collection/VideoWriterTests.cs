using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.YouTube;
using YoutubeStatKeeper.Service.Workers;
using YoutubeStatKeeper.Service.Workers.Collection;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

public class VideoWriterTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"ysk-writer-{Guid.NewGuid():N}.db");

    private AppDbContext CreateDb() => new(
        new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_dbPath}").Options);

    private static VideoDto BaseVideoDto() => new(
        VideoId: "vid1",
        Metadata: new VideoMetadata(
            Title: "Title",
            ChannelId: "ch1",
            ChannelTitle: "Chan",
            PublishedAt: new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            DurationSeconds: 100,
            Tags: "a,b",
            Description: "desc",
            CategoryId: "10"),
        ViewCount: 1,
        LikeCount: 2,
        CommentCount: 3);

    private static async Task<CollectionRun> SeedRunAsync(AppDbContext db)
    {
        await db.Database.MigrateAsync();
        var run = new CollectionRun
        {
            SnapshotDate = KstDate.DateOf(DateTime.UtcNow),
            Trigger = CollectionRunTrigger.Manual,
            Status = CollectionRunStatus.Running,
            StartedAt = DateTime.UtcNow
        };
        db.CollectionRuns.Add(run);
        await db.SaveChangesAsync();
        return run;
    }

    [Test]
    public async Task UpsertAsync_SameMetadata_DoesNotAppendHistory()
    {
        await using var db = CreateDb();
        var run = await SeedRunAsync(db);
        var writer = new VideoWriter(db, TimeProvider.System);

        await writer.UpsertAsync([BaseVideoDto()], run, CancellationToken.None);
        await db.SaveChangesAsync();
        var second = await writer.UpsertAsync([BaseVideoDto() with { ViewCount = 999 }], run, CancellationToken.None);
        await db.SaveChangesAsync();

        await Assert.That(second).IsEqualTo(new UpsertResult(NewCount: 0, MetadataChangeCount: 0));
        await Assert.That(await db.VideoMetadataHistories.CountAsync()).IsEqualTo(1);
        await Assert.That((await db.VideoStatsDailies.SingleAsync()).ViewCount).IsEqualTo(999);
    }

    [Test]
    public async Task UpsertAsync_AnyMetadataFieldChange_CountsAsChangeAndAppendsHistory()
    {
        await using var db = CreateDb();
        var run = await SeedRunAsync(db);
        var writer = new VideoWriter(db, TimeProvider.System);
        var dto = BaseVideoDto();

        var first = await writer.UpsertAsync(
            [dto with { Metadata = dto.Metadata with { PrivacyStatus = "public" } }], run, CancellationToken.None);
        await db.SaveChangesAsync();
        await Assert.That(first.NewCount).IsEqualTo(1);

        var second = await writer.UpsertAsync(
            [dto with { Metadata = dto.Metadata with { PrivacyStatus = "unlisted" } }], run, CancellationToken.None);
        await db.SaveChangesAsync();

        await Assert.That(second).IsEqualTo(new UpsertResult(NewCount: 0, MetadataChangeCount: 1));
        await using var verify = CreateDb();
        var history = await verify.VideoMetadataHistories.OrderBy(h => h.Id).ToListAsync();
        await Assert.That(history.Count).IsEqualTo(2);
        await Assert.That(history[1].Metadata.PrivacyStatus).IsEqualTo("unlisted");
        await Assert.That((await verify.Videos.SingleAsync()).Metadata.PrivacyStatus).IsEqualTo("unlisted");
    }

    [Test]
    public async Task TransitionAsync_ThenUpsert_RecordsEachStatusChangeOnce()
    {
        await using var db = CreateDb();
        var run = await SeedRunAsync(db);
        var writer = new VideoWriter(db, TimeProvider.System);

        await writer.UpsertAsync([BaseVideoDto()], run, CancellationToken.None);
        await db.SaveChangesAsync();

        var first = await writer.TransitionAsync(["vid1"], CollectionStatus.Unavailable, run, CancellationToken.None);
        await db.SaveChangesAsync();
        var repeated = await writer.TransitionAsync(["vid1"], CollectionStatus.Unavailable, run, CancellationToken.None);
        await db.SaveChangesAsync();
        await writer.UpsertAsync([BaseVideoDto()], run, CancellationToken.None);
        await db.SaveChangesAsync();

        await Assert.That(first).IsEqualTo(1);
        await Assert.That(repeated).IsEqualTo(0);
        await using var verify = CreateDb();
        var statuses = await verify.VideoStatusHistories.OrderBy(h => h.Id).Select(h => h.Status).ToListAsync();
        await Assert.That(statuses).IsEquivalentTo(
            new[] { CollectionStatus.Available, CollectionStatus.Unavailable, CollectionStatus.Available });
        await Assert.That((await verify.Videos.SingleAsync()).Status).IsEqualTo(CollectionStatus.Available);
    }

    [Test]
    public async Task UntrackAllExceptAsync_MarksOnlyVideosOutsideTrackedSet()
    {
        await using var db = CreateDb();
        var run = await SeedRunAsync(db);
        var writer = new VideoWriter(db, TimeProvider.System);
        await writer.UpsertAsync(
            [BaseVideoDto(), BaseVideoDto() with { VideoId = "vid2" }], run, CancellationToken.None);
        await db.SaveChangesAsync();

        var untracked = await writer.UntrackAllExceptAsync(new HashSet<string> { "vid1" }, run, CancellationToken.None);
        await db.SaveChangesAsync();

        await Assert.That(untracked).IsEqualTo(1);
        await using var verify = CreateDb();
        await Assert.That((await verify.Videos.SingleAsync(v => v.VideoId == "vid1")).Status).IsEqualTo(CollectionStatus.Available);
        await Assert.That((await verify.Videos.SingleAsync(v => v.VideoId == "vid2")).Status).IsEqualTo(CollectionStatus.Untracked);
    }

    public void Dispose()
    {
        foreach (var path in new[] { _dbPath, _dbPath + "-wal", _dbPath + "-shm" })
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
