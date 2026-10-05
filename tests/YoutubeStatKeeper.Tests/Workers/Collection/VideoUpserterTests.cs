using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.YouTube;
using YoutubeStatKeeper.Service.Workers;
using YoutubeStatKeeper.Service.Workers.Collection;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

public class VideoUpserterTests
{
    private static Video BaseVideo() => new()
    {
        VideoId = "vid1",
        Title = "Title",
        ChannelId = "ch1",
        ChannelTitle = "Chan",
        PublishedAt = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        Duration = 100,
        Tags = "a,b",
        Description = "desc",
        CategoryId = "10",
    };

    private static VideoDto BaseVideoDto() => new(
        VideoId: "vid1",
        Title: "Title",
        ChannelId: "ch1",
        ChannelTitle: "Chan",
        PublishedAt: new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        DurationSeconds: 100,
        Tags: "a,b",
        Description: "desc",
        CategoryId: "10",
        ViewCount: 1,
        LikeCount: 2,
        CommentCount: 3
    );

    [Test]
    public async Task HasMetadataChanged_Video_NoChange_ReturnsFalse()
    {
        var video = BaseVideo();
        var dto = BaseVideoDto();
        await Assert.That(VideoUpserter.HasMetadataChanged(video, dto)).IsFalse();
    }

    [Test]
    [Arguments("Title")]
    [Arguments("ChannelId")]
    [Arguments("ChannelTitle")]
    [Arguments("Tags")]
    [Arguments("Description")]
    [Arguments("CategoryId")]
    public async Task HasMetadataChanged_Video_StringFieldChange_ReturnsTrue(string field)
    {
        var video = BaseVideo();
        var dto = BaseVideoDto() with
        {
            Title = field == "Title" ? "Changed" : dtoTitle(),
            ChannelId = field == "ChannelId" ? "changed" : dtoChannelId(),
            ChannelTitle = field == "ChannelTitle" ? "Changed" : dtoChannelTitle(),
            Tags = field == "Tags" ? "changed" : dtoTags(),
            Description = field == "Description" ? "changed" : dtoDesc(),
            CategoryId = field == "CategoryId" ? "99" : dtoCat(),
        };

        string dtoTitle() => BaseVideoDto().Title;
        string dtoChannelId() => BaseVideoDto().ChannelId;
        string dtoChannelTitle() => BaseVideoDto().ChannelTitle;
        string? dtoTags() => BaseVideoDto().Tags;
        string? dtoDesc() => BaseVideoDto().Description;
        string? dtoCat() => BaseVideoDto().CategoryId;

        await Assert.That(VideoUpserter.HasMetadataChanged(video, dto)).IsTrue();
    }

    [Test]
    public async Task HasMetadataChanged_Video_DurationChange_ReturnsTrue()
    {
        var video = BaseVideo();
        var dto = BaseVideoDto() with { DurationSeconds = 999 };
        await Assert.That(VideoUpserter.HasMetadataChanged(video, dto)).IsTrue();
    }

    [Test]
    public async Task HasMetadataChanged_Video_PublishedAtChange_ReturnsTrue()
    {
        var video = BaseVideo();
        var dto = BaseVideoDto() with { PublishedAt = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc) };
        await Assert.That(VideoUpserter.HasMetadataChanged(video, dto)).IsTrue();
    }

    [Test]
    public async Task ProcessAsync_NewFieldChange_CountsAsMetadataChangeAndAppendsHistory()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"ysk-upserter-{Guid.NewGuid():N}.db");
        try
        {
            var today = KstDate.Today;
            var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={dbPath}").Options;

            await using var db = new AppDbContext(options);
            await db.Database.MigrateAsync();

            var run = new CollectionRun
            {
                SnapshotDate = today,
                Trigger = CollectionRunTrigger.Manual,
                Status = CollectionRunStatus.Running,
                StartedAt = DateTime.UtcNow
            };
            db.CollectionRuns.Add(run);
            await db.SaveChangesAsync();

            var upserter = new VideoUpserter(db);
            var first = await upserter.ProcessAsync(
                BaseVideoDto() with { PrivacyStatus = "public" }, today, run.Id, CancellationToken.None);
            await db.SaveChangesAsync();
            await Assert.That(first.IsNew).IsTrue();

            var second = await upserter.ProcessAsync(
                BaseVideoDto() with { PrivacyStatus = "unlisted" }, today, run.Id, CancellationToken.None);
            await db.SaveChangesAsync();

            await Assert.That(second.IsNew).IsFalse();
            await Assert.That(second.MetadataChanged).IsTrue();

            var history = await db.VideoMetadataHistories.OrderBy(h => h.Id).ToListAsync();
            await Assert.That(history.Count).IsEqualTo(2);
            await Assert.That(history[1].PrivacyStatus).IsEqualTo("unlisted");
            await Assert.That((await db.Videos.FindAsync(["vid1"]))!.PrivacyStatus).IsEqualTo("unlisted");
        }
        finally
        {
            foreach (var path in new[] { dbPath, dbPath + "-wal", dbPath + "-shm" })
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }
    }
}
