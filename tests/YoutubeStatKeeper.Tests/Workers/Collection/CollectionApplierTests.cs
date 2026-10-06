using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.YouTube;
using YoutubeStatKeeper.Service.Workers;
using YoutubeStatKeeper.Service.Workers.Collection;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

public class CollectionApplierTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"ysk-applier-{Guid.NewGuid():N}.db");

    private AppDbContext CreateDb() => new(
        new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={_dbPath}")
            .Options);

    private static CollectionApplier CreateApplier(AppDbContext db) => new(
        db,
        new VideoWriter(db, TimeProvider.System),
        new ChannelWriter(db, TimeProvider.System),
        TimeProvider.System,
        NullLogger<CollectionApplier>.Instance);

    private static async Task<CollectionRun> SeedRunningAsync(AppDbContext db)
    {
        var run = new CollectionRun
        {
            SnapshotDate = KstDate.DateOf(DateTime.UtcNow),
            Trigger = CollectionRunTrigger.Manual,
            Status = CollectionRunStatus.Running,
            StartedAt = DateTime.UtcNow,
        };
        db.CollectionRuns.Add(run);
        await db.SaveChangesAsync();
        return run;
    }

    private static VideoDto Video(string id, string channelId) => new(
        VideoId: id,
        Metadata: new VideoMetadata(
            Title: $"Title {id}",
            ChannelId: channelId,
            ChannelTitle: "Chan",
            PublishedAt: new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            DurationSeconds: 100,
            Tags: null,
            Description: null,
            CategoryId: null),
        ViewCount: 1,
        LikeCount: 2,
        CommentCount: 3);

    private static ChannelDto Channel(string id) => new(
        ChannelId: id,
        Metadata: new ChannelMetadata(
            Title: $"Title {id}",
            Description: null,
            CustomUrl: null,
            PublishedAt: new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
        SubscriberCount: 10,
        ViewCount: 20,
        VideoCount: 1);

    [Test]
    public async Task ApplyAsync_Snapshot_CreatesRowsAndMarksRunSucceeded()
    {
        await using var db = CreateDb();
        await db.Database.MigrateAsync();
        var run = await SeedRunningAsync(db);
        var snapshot = new CollectionSnapshot(
            ["v1", "v2", "v3"],
            [Video("v1", "ch1"), Video("v2", "ch1")],
            [Channel("ch1")],
            QuotaUnits: 7);

        await CreateApplier(db).ApplyAsync(run, snapshot, CancellationToken.None);

        await using var verify = CreateDb();
        var saved = await verify.CollectionRuns.SingleAsync();
        await Assert.That(saved.Status).IsEqualTo(CollectionRunStatus.Succeeded);
        await Assert.That(saved.FinishedAt).IsNotNull();
        await Assert.That(saved.SourceCount).IsEqualTo(3);
        await Assert.That(saved.QuotaUnits).IsEqualTo(7);
        await Assert.That(saved.VideoCount).IsEqualTo(2);
        await Assert.That(saved.NewVideoCount).IsEqualTo(2);
        await Assert.That(saved.ChannelCount).IsEqualTo(1);
        await Assert.That(saved.NewChannelCount).IsEqualTo(1);
        await Assert.That(await verify.Videos.CountAsync()).IsEqualTo(2);
        await Assert.That(await verify.Channels.CountAsync()).IsEqualTo(1);
        await Assert.That(await verify.VideoStatsDailies.CountAsync()).IsEqualTo(2);
        await Assert.That(await verify.ChannelStatsDailies.CountAsync()).IsEqualTo(1);
    }

    [Test]
    public async Task ApplyAsync_ChannelNotInSnapshot_MarksExistingChannelUnavailable()
    {
        await using var db = CreateDb();
        await db.Database.MigrateAsync();
        db.Channels.Add(new Channel
        {
            ChannelId = "ch1",
            Metadata = new ChannelMetadata("Chan", null, null, null),
            Status = CollectionStatus.Available,
            UpdatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
        var run = await SeedRunningAsync(db);
        var snapshot = new CollectionSnapshot(["v1"], [Video("v1", "ch1")], [], QuotaUnits: 2);

        await CreateApplier(db).ApplyAsync(run, snapshot, CancellationToken.None);

        await using var verify = CreateDb();
        var channel = await verify.Channels.SingleAsync(c => c.ChannelId == "ch1");
        await Assert.That(channel.Status).IsEqualTo(CollectionStatus.Unavailable);
        var saved = await verify.CollectionRuns.SingleAsync();
        await Assert.That(saved.UnavailableTransitionCount).IsEqualTo(1);
        await Assert.That(saved.Status).IsEqualTo(CollectionRunStatus.Succeeded);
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
