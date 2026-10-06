using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.VideoSource;
using YoutubeStatKeeper.Core.YouTube;
using YoutubeStatKeeper.Service.Workers;
using YoutubeStatKeeper.Service.Workers.Collection;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

public class CollectionServiceAvailabilityTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"ysk-test-{Guid.NewGuid():N}.db");

    private AppDbContext CreateDb() => new(
        new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={_dbPath}")
            .Options);

    private CollectionService CreateService(IVideoIdSource source, IYouTubeClient youTube)
    {
        var db = CreateDb();
        return new CollectionService(
            db,
            new CollectionFetcher(source, youTube, new RetryPolicy(TimeProvider.System, NullLogger<RetryPolicy>.Instance), NullLogger<CollectionFetcher>.Instance),
            new CollectionApplier(db, new VideoWriter(db, TimeProvider.System), new ChannelWriter(db, TimeProvider.System), TimeProvider.System, NullLogger<CollectionApplier>.Instance),
            Options.Create(new CollectionOptions()),
            TimeProvider.System,
            NullLogger<CollectionService>.Instance);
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
    public async Task RunAsync_MarksChannelUnavailable_WhenReferencedButNotReturned()
    {
        await using (var db = CreateDb())
        {
            await db.Database.MigrateAsync();
            db.Channels.Add(new Channel
            {
                ChannelId = "ch1",
                Metadata = new ChannelMetadata("Chan", null, null, null),
                Status = CollectionStatus.Available,
                UpdatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        var source = Substitute.For<IVideoIdSource>();
        source.GetTrackedVideoIdsAsync(Arg.Any<CancellationToken>())
            .Returns(new List<string> { "vid00000001" });

        var youTube = Substitute.For<IYouTubeClient>();
        youTube.GetVideosAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(new List<VideoDto> { Video("vid00000001", "ch1") });
        youTube.GetChannelsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(new List<ChannelDto>());

        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);

        await using (var db = CreateDb())
        {
            var channel = await db.Channels.FindAsync(["ch1"]);
            await Assert.That(channel!.Status).IsEqualTo(CollectionStatus.Unavailable);
        }
    }

    [Test]
    public async Task RunAsync_RestoresChannelAvailability_WhenReturnedAgain()
    {
        await using (var db = CreateDb())
        {
            await db.Database.MigrateAsync();
            db.Channels.Add(new Channel
            {
                ChannelId = "ch1",
                Metadata = new ChannelMetadata("Chan", null, null, null),
                Status = CollectionStatus.Available,
                UpdatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        var source = Substitute.For<IVideoIdSource>();
        source.GetTrackedVideoIdsAsync(Arg.Any<CancellationToken>())
            .Returns(new List<string> { "vid00000001" });

        var youTube = Substitute.For<IYouTubeClient>();
        youTube.GetVideosAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(new List<VideoDto> { Video("vid00000001", "ch1") });
        youTube.GetChannelsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(new List<ChannelDto>());

        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);

        await using (var db = CreateDb())
        {
            await Assert.That((await db.Channels.FindAsync(["ch1"]))!.Status).IsEqualTo(CollectionStatus.Unavailable);
        }

        youTube.GetChannelsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(new List<ChannelDto> { Channel("ch1") });

        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);

        await using (var db = CreateDb())
        {
            await Assert.That((await db.Channels.FindAsync(["ch1"]))!.Status).IsEqualTo(CollectionStatus.Available);
        }
    }

    [Test]
    public async Task RunAsync_CreatesAvailableStatusHistory_OnFirstCollection()
    {
        await using (var db = CreateDb())
        {
            await db.Database.MigrateAsync();
        }

        var source = Substitute.For<IVideoIdSource>();
        source.GetTrackedVideoIdsAsync(Arg.Any<CancellationToken>())
            .Returns(new List<string> { "vid00000001" });

        var youTube = Substitute.For<IYouTubeClient>();
        youTube.GetVideosAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(new List<VideoDto> { Video("vid00000001", "ch1") });
        youTube.GetChannelsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(new List<ChannelDto> { Channel("ch1") });

        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);

        await using (var db = CreateDb())
        {
            var video = await db.Videos.FindAsync(["vid00000001"]);
            await Assert.That(video!.Status).IsEqualTo(CollectionStatus.Available);

            var videoHistory = await db.VideoStatusHistories
                .Where(h => h.VideoId == "vid00000001").ToListAsync();
            await Assert.That(videoHistory.Count).IsEqualTo(1);
            await Assert.That(videoHistory[0].Status).IsEqualTo(CollectionStatus.Available);

            var channelHistory = await db.ChannelStatusHistories
                .Where(h => h.ChannelId == "ch1").ToListAsync();
            await Assert.That(channelHistory.Count).IsEqualTo(1);
            await Assert.That(channelHistory[0].Status).IsEqualTo(CollectionStatus.Available);
        }

        // Same-day rerun must not duplicate the Available row.
        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);

        await using (var db = CreateDb())
        {
            await Assert.That(await db.VideoStatusHistories.CountAsync(h => h.VideoId == "vid00000001")).IsEqualTo(1);
            await Assert.That(await db.ChannelStatusHistories.CountAsync(h => h.ChannelId == "ch1")).IsEqualTo(1);
        }
    }

    [Test]
    public async Task RunAsync_MarksVideoUnavailable_WithHistory_AndNoDuplicateOnRerun()
    {
        await using (var db = CreateDb())
        {
            await db.Database.MigrateAsync();
        }

        var source = Substitute.For<IVideoIdSource>();
        source.GetTrackedVideoIdsAsync(Arg.Any<CancellationToken>())
            .Returns(new List<string> { "vid00000001" });

        var youTube = Substitute.For<IYouTubeClient>();
        youTube.GetVideosAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(new List<VideoDto> { Video("vid00000001", "ch1") });
        youTube.GetChannelsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(new List<ChannelDto> { Channel("ch1") });

        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);

        // Simulate the video becoming private/deleted: still tracked, no longer returned.
        youTube.GetVideosAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(new List<VideoDto>());

        // 반환 영상이 전부 사라지는 변화는 소스 이상 가드 대상이므로, 상태 전이 검증을 위해 우회한다.
        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual, allowShrink: true);

        await using (var db = CreateDb())
        {
            var video = await db.Videos.FindAsync(["vid00000001"]);
            await Assert.That(video!.Status).IsEqualTo(CollectionStatus.Unavailable);

            var history = await db.VideoStatusHistories
                .Where(h => h.VideoId == "vid00000001")
                .OrderBy(h => h.Id).ToListAsync();
            await Assert.That(history.Count).IsEqualTo(2);
            await Assert.That(history[0].Status).IsEqualTo(CollectionStatus.Available);
            await Assert.That(history[1].Status).IsEqualTo(CollectionStatus.Unavailable);
        }

        // Rerun while still unavailable must not append again.
        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);

        await using (var db = CreateDb())
        {
            await Assert.That(await db.VideoStatusHistories.CountAsync(h => h.VideoId == "vid00000001")).IsEqualTo(2);
        }
    }

    [Test]
    public async Task RunAsync_RestoresVideoAvailability_WhenReturnedAgain()
    {
        await using (var db = CreateDb())
        {
            await db.Database.MigrateAsync();
        }

        var source = Substitute.For<IVideoIdSource>();
        source.GetTrackedVideoIdsAsync(Arg.Any<CancellationToken>())
            .Returns(new List<string> { "vid00000001" });

        var youTube = Substitute.For<IYouTubeClient>();
        youTube.GetVideosAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(new List<VideoDto> { Video("vid00000001", "ch1") });
        youTube.GetChannelsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(new List<ChannelDto> { Channel("ch1") });

        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);

        youTube.GetVideosAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(new List<VideoDto>());

        // 반환 영상이 전부 사라지는 변화는 소스 이상 가드 대상이므로, 상태 전이 검증을 위해 우회한다.
        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual, allowShrink: true);

        youTube.GetVideosAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(new List<VideoDto> { Video("vid00000001", "ch1") });

        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);

        await using (var db = CreateDb())
        {
            var video = await db.Videos.FindAsync(["vid00000001"]);
            await Assert.That(video!.Status).IsEqualTo(CollectionStatus.Available);

            var history = await db.VideoStatusHistories
                .Where(h => h.VideoId == "vid00000001")
                .OrderBy(h => h.Id).ToListAsync();
            await Assert.That(history.Count).IsEqualTo(3);
            await Assert.That(history[2].Status).IsEqualTo(CollectionStatus.Available);
        }
    }

    [Test]
    public async Task RunAsync_MarksVideoUntracked_WhenDroppedFromSource()
    {
        await using (var db = CreateDb())
        {
            await db.Database.MigrateAsync();
        }

        var source = Substitute.For<IVideoIdSource>();
        source.GetTrackedVideoIdsAsync(Arg.Any<CancellationToken>())
            .Returns(new List<string> { "vid00000001", "vid00000002" });

        var youTube = Substitute.For<IYouTubeClient>();
        youTube.GetVideosAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(args =>
            {
                var ids = (IReadOnlyList<string>)args[0]!;
                return ids.Select(id => Video(id, "ch1")).ToList();
            });
        youTube.GetChannelsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(new List<ChannelDto> { Channel("ch1") });

        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);

        // v2 drops out of the source list.
        source.GetTrackedVideoIdsAsync(Arg.Any<CancellationToken>())
            .Returns(new List<string> { "vid00000001" });

        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);

        await using (var db = CreateDb())
        {
            var v2 = await db.Videos.FindAsync(["vid00000002"]);
            await Assert.That(v2!.Status).IsEqualTo(CollectionStatus.Untracked);

            var history = await db.VideoStatusHistories
                .Where(h => h.VideoId == "vid00000002")
                .OrderBy(h => h.Id).ToListAsync();
            await Assert.That(history[^1].Status).IsEqualTo(CollectionStatus.Untracked);

            var v1 = await db.Videos.FindAsync(["vid00000001"]);
            await Assert.That(v1!.Status).IsEqualTo(CollectionStatus.Available);
        }

        var countAfterSweep = await GetVideoHistoryCountAsync("vid00000002");

        // Rerun must not duplicate the Untracked row.
        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);
        await Assert.That(await GetVideoHistoryCountAsync("vid00000002")).IsEqualTo(countAfterSweep);

        // Re-adding to the source restores Available.
        source.GetTrackedVideoIdsAsync(Arg.Any<CancellationToken>())
            .Returns(new List<string> { "vid00000001", "vid00000002" });

        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);

        await using (var db = CreateDb())
        {
            var v2 = await db.Videos.FindAsync(["vid00000002"]);
            await Assert.That(v2!.Status).IsEqualTo(CollectionStatus.Available);

            var history = await db.VideoStatusHistories
                .Where(h => h.VideoId == "vid00000002")
                .OrderBy(h => h.Id).ToListAsync();
            await Assert.That(history[^1].Status).IsEqualTo(CollectionStatus.Available);
        }
    }

    [Test]
    public async Task RunAsync_MarksChannelUntracked_WhenNoLongerReferenced()
    {
        await using (var db = CreateDb())
        {
            await db.Database.MigrateAsync();
        }

        var source = Substitute.For<IVideoIdSource>();
        source.GetTrackedVideoIdsAsync(Arg.Any<CancellationToken>())
            .Returns(new List<string> { "vid00000001", "vid00000002" });

        var youTube = Substitute.For<IYouTubeClient>();
        youTube.GetVideosAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(args =>
            {
                var ids = (IReadOnlyList<string>)args[0]!;
                return ids.Select(id => Video(id, id == "vid00000001" ? "ch1" : "ch2")).ToList();
            });
        youTube.GetChannelsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(args =>
            {
                var ids = (IReadOnlyList<string>)args[0]!;
                return ids.Select(Channel).ToList();
            });

        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);

        // v2 (the only video referencing ch2) drops out.
        source.GetTrackedVideoIdsAsync(Arg.Any<CancellationToken>())
            .Returns(new List<string> { "vid00000001" });

        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);

        await using (var db = CreateDb())
        {
            var ch2 = await db.Channels.FindAsync(["ch2"]);
            await Assert.That(ch2!.Status).IsEqualTo(CollectionStatus.Untracked);

            var history = await db.ChannelStatusHistories
                .Where(h => h.ChannelId == "ch2")
                .OrderBy(h => h.Id).ToListAsync();
            await Assert.That(history[^1].Status).IsEqualTo(CollectionStatus.Untracked);

            var ch1 = await db.Channels.FindAsync(["ch1"]);
            await Assert.That(ch1!.Status).IsEqualTo(CollectionStatus.Available);
        }
    }

    [Test]
    public async Task RunAsync_StoresStatusAsString_InDatabase()
    {
        await using (var db = CreateDb())
        {
            await db.Database.MigrateAsync();
        }

        var source = Substitute.For<IVideoIdSource>();
        source.GetTrackedVideoIdsAsync(Arg.Any<CancellationToken>())
            .Returns(new List<string> { "vid00000001" });

        var youTube = Substitute.For<IYouTubeClient>();
        youTube.GetVideosAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(new List<VideoDto> { Video("vid00000001", "ch1") });
        youTube.GetChannelsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(new List<ChannelDto> { Channel("ch1") });

        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);

        await using (var db = CreateDb())
        {
            var videoStatuses = await db.Database
                .SqlQueryRaw<string>("""SELECT DISTINCT status AS "Value" FROM video_status_history""")
                .ToListAsync();
            await Assert.That(videoStatuses).Contains("Available");

            var channelStatuses = await db.Database
                .SqlQueryRaw<string>("""SELECT DISTINCT status AS "Value" FROM channel_status_history""")
                .ToListAsync();
            await Assert.That(channelStatuses).Contains("Available");
        }
    }

    private async Task<int> GetVideoHistoryCountAsync(string videoId)
    {
        await using var db = CreateDb();
        return await db.VideoStatusHistories.CountAsync(h => h.VideoId == videoId);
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
