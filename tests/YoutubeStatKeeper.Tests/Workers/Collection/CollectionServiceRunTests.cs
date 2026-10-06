using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.VideoSource;
using YoutubeStatKeeper.Core.YouTube;
using YoutubeStatKeeper.Service.Workers;
using YoutubeStatKeeper.Service.Workers.Collection;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

public class CollectionServiceRunTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"ysk-runs-{Guid.NewGuid():N}.db");

    private AppDbContext CreateDb() => new(
        new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={_dbPath}")
            .Options);

    private CollectionService CreateService(IVideoIdSource source, IYouTubeClient youTube)
        => CreateService(source, youTube, new CollectionOptions());

    private CollectionService CreateService(
        IVideoIdSource source, IYouTubeClient youTube, CollectionOptions collectionOptions, TimeProvider? time = null)
    {
        time ??= TimeProvider.System;
        var db = CreateDb();
        return new CollectionService(
            db,
            new CollectionFetcher(source, youTube, new RetryPolicy(time, NullLogger<RetryPolicy>.Instance), NullLogger<CollectionFetcher>.Instance),
            new CollectionApplier(db, new VideoWriter(db, time), new ChannelWriter(db, time), time, NullLogger<CollectionApplier>.Instance),
            Options.Create(collectionOptions),
            time,
            NullLogger<CollectionService>.Instance);
    }

    private async Task MigrateAsync()
    {
        await using var db = CreateDb();
        await db.Database.MigrateAsync();
    }

    private static IVideoIdSource SourceOf(params string[] ids)
    {
        var source = Substitute.For<IVideoIdSource>();
        source.GetTrackedVideoIdsAsync(Arg.Any<CancellationToken>()).Returns(ids.ToList());
        return source;
    }

    private static IYouTubeClient CreateYouTube()
    {
        var youTube = Substitute.For<IYouTubeClient>();
        youTube.GetVideosAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(args => ((IReadOnlyList<string>)args[0]!).Select(id => Video(id, "ch1")).ToList());
        youTube.GetChannelsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(args => ((IReadOnlyList<string>)args[0]!).Select(Channel).ToList());
        return youTube;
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
    [Arguments("2026-10-05T14:59:59Z", "2026-10-05")]
    [Arguments("2026-10-05T15:00:00Z", "2026-10-06")]
    public async Task RunAsync_SnapshotDate_FollowsKstMidnight(string nowUtc, string expectedDate)
    {
        await MigrateAsync();
        var time = new FakeTimeProvider(DateTimeOffset.Parse(nowUtc));

        var run = await CreateService(SourceOf("vid00000001"), CreateYouTube(), new CollectionOptions(), time)
            .RunAsync(CollectionRunTrigger.Manual);

        await Assert.That(run!.SnapshotDate).IsEqualTo(DateOnly.Parse(expectedDate));
        await Assert.That(run.StartedAt).IsEqualTo(time.GetUtcNow().UtcDateTime);
    }

    [Test]
    public async Task RunAsync_Success_RecordsSingleSucceededRunWithCounts()
    {
        await MigrateAsync();

        await CreateService(SourceOf("vid00000001", "vid00000002"), CreateYouTube()).RunAsync(CollectionRunTrigger.Scheduled);

        await using var db = CreateDb();
        var run = await db.CollectionRuns.SingleAsync();
        await Assert.That(run.Status).IsEqualTo(CollectionRunStatus.Succeeded);
        await Assert.That(run.Trigger).IsEqualTo(CollectionRunTrigger.Scheduled);
        await Assert.That(run.FinishedAt).IsNotNull();
        await Assert.That(run.Error).IsNull();
        await Assert.That(run.SourceCount).IsEqualTo(2);
        await Assert.That(run.VideoCount).IsEqualTo(2);
        await Assert.That(run.NewVideoCount).IsEqualTo(2);
        await Assert.That(run.VideoMetadataChangeCount).IsEqualTo(0);
        await Assert.That(run.ChannelCount).IsEqualTo(1);
        await Assert.That(run.NewChannelCount).IsEqualTo(1);
        await Assert.That(run.ChannelMetadataChangeCount).IsEqualTo(0);
        await Assert.That(run.UnavailableTransitionCount).IsEqualTo(0);
        await Assert.That(run.UntrackedTransitionCount).IsEqualTo(0);
        // 영상 1청크 + 채널 1청크
        await Assert.That(run.QuotaUnits).IsEqualTo(2);
    }

    [Test]
    public async Task RunAsync_SecondNonForcedRunSameDay_IsSkipped()
    {
        await MigrateAsync();
        var source = SourceOf("vid00000001");
        var youTube = CreateYouTube();

        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Scheduled);
        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Scheduled);

        await using var db = CreateDb();
        await Assert.That(await db.CollectionRuns.CountAsync()).IsEqualTo(1);
    }

    [Test]
    public async Task RunAsync_ChannelFetchFails_RecordsFailedRunAndPersistsNoData()
    {
        await MigrateAsync();

        var youTube = CreateYouTube();
        youTube.GetChannelsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns<IReadOnlyList<ChannelDto>>(_ => throw new InvalidOperationException("boom"));

        await Assert.That(async () => await CreateService(SourceOf("vid00000001"), youTube).RunAsync(CollectionRunTrigger.Manual))
            .Throws<InvalidOperationException>();

        await using var db = CreateDb();
        var run = await db.CollectionRuns.SingleAsync();
        await Assert.That(run.Status).IsEqualTo(CollectionRunStatus.Failed);
        await Assert.That(run.Error).IsNotNull();
        await Assert.That(run.FinishedAt).IsNotNull();
        await Assert.That(await db.Videos.CountAsync()).IsEqualTo(0);
        await Assert.That(await db.VideoStatsDailies.CountAsync()).IsEqualTo(0);
        await Assert.That(await db.ChannelStatsDailies.CountAsync()).IsEqualTo(0);
    }

    [Test]
    public async Task RunAsync_ForcedRerunWithVideoDropped_RemovesOnlyItsStaleStatsRow()
    {
        await MigrateAsync();
        var youTube = CreateYouTube();

        await CreateService(SourceOf("vid00000001", "vid00000002"), youTube).RunAsync(CollectionRunTrigger.Manual);
        await CreateService(SourceOf("vid00000001"), youTube).RunAsync(CollectionRunTrigger.Manual);

        await using var db = CreateDb();
        var runs = await db.CollectionRuns.OrderBy(r => r.Id).ToListAsync();
        await Assert.That(runs.Count).IsEqualTo(2);

        var stats = await db.VideoStatsDailies.Where(s => s.SnapshotDate == runs[1].SnapshotDate).ToListAsync();
        await Assert.That(stats.Count).IsEqualTo(1);
        await Assert.That(stats[0].VideoId).IsEqualTo("vid00000001");
        await Assert.That(stats[0].RunId).IsEqualTo(runs[1].Id);
    }

    [Test]
    public async Task RunAsync_UnavailableThenRemovedFromSource_BecomesUntracked()
    {
        await MigrateAsync();
        var youTube = CreateYouTube();

        await CreateService(SourceOf("vid00000001", "vid00000002"), youTube).RunAsync(CollectionRunTrigger.Manual);

        // v2: 소스에는 있지만 API가 반환하지 않음 -> Unavailable
        youTube.GetVideosAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(args => ((IReadOnlyList<string>)args[0]!)
                .Where(id => id != "vid00000002").Select(id => Video(id, "ch1")).ToList());
        await CreateService(SourceOf("vid00000001", "vid00000002"), youTube).RunAsync(CollectionRunTrigger.Manual);

        await using (var db = CreateDb())
        {
            await Assert.That((await db.Videos.FindAsync(["vid00000002"]))!.Status).IsEqualTo(CollectionStatus.Unavailable);
        }

        // v2가 소스에서도 빠지면 Untracked가 우선한다.
        await CreateService(SourceOf("vid00000001"), youTube).RunAsync(CollectionRunTrigger.Manual);

        await using (var db = CreateDb())
        {
            await Assert.That((await db.Videos.FindAsync(["vid00000002"]))!.Status).IsEqualTo(CollectionStatus.Untracked);
        }
    }

    [Test]
    public async Task RunAsync_ManualWhileAnotherRunIsRunning_ThrowsAndLeavesNoExtraRun()
    {
        await MigrateAsync();
        await using (var seed = CreateDb())
        {
            seed.CollectionRuns.Add(new CollectionRun
            {
                SnapshotDate = KstDate.DateOf(DateTime.UtcNow),
                Trigger = CollectionRunTrigger.Scheduled,
                Status = CollectionRunStatus.Running,
                StartedAt = DateTime.UtcNow,
            });
            await seed.SaveChangesAsync();
        }

        await Assert.That(async () => await CreateService(SourceOf("vid00000001"), CreateYouTube()).RunAsync(CollectionRunTrigger.Manual))
            .Throws<CollectionAlreadyRunningException>();

        await using var db = CreateDb();
        var run = await db.CollectionRuns.SingleAsync();
        await Assert.That(run.Status).IsEqualTo(CollectionRunStatus.Running);
    }

    [Test]
    public async Task RunAsync_ImportedTrigger_ThrowsArgumentOutOfRange()
    {
        await MigrateAsync();

        await Assert.That(async () => await CreateService(SourceOf("vid00000001"), CreateYouTube()).RunAsync(CollectionRunTrigger.Imported))
            .Throws<ArgumentOutOfRangeException>();

        await using var db = CreateDb();
        await Assert.That(await db.CollectionRuns.CountAsync()).IsEqualTo(0);
    }

    private static string[] Ids(int from, int count) =>
        Enumerable.Range(from, count).Select(i => $"vid{i:D8}").ToArray();

    [Test]
    public async Task RunAsync_SourceShrinksBelowThreshold_AbortsAndAppliesNothing()
    {
        await MigrateAsync();
        var youTube = CreateYouTube();
        await CreateService(SourceOf(Ids(1, 10)), youTube).RunAsync(CollectionRunTrigger.Manual);

        var run = await CreateService(SourceOf(Ids(1, 4)), youTube).RunAsync(CollectionRunTrigger.Manual);

        await Assert.That(run).IsNotNull();
        await using var db = CreateDb();
        var runs = await db.CollectionRuns.OrderBy(r => r.Id).ToListAsync();
        await Assert.That(runs.Count).IsEqualTo(2);
        var aborted = runs[1];
        await Assert.That(aborted.Id).IsEqualTo(run!.Id);
        await Assert.That(aborted.Status).IsEqualTo(CollectionRunStatus.Aborted);
        await Assert.That(aborted.Error).IsNotNull();
        await Assert.That(aborted.FinishedAt).IsNotNull();
        await Assert.That(aborted.SourceCount).IsEqualTo(4);
        await Assert.That(aborted.VideoCount).IsEqualTo(4);
        await Assert.That(aborted.QuotaUnits).IsGreaterThan(0);
        await Assert.That(aborted.UntrackedTransitionCount).IsEqualTo(0);

        // 이전 데이터는 그대로: 소스에서 빠진 영상도 추적 제외로 바뀌지 않고, 이번 run의 통계 행도 없다.
        await Assert.That(await db.Videos.CountAsync(v => v.Status == CollectionStatus.Untracked)).IsEqualTo(0);
        await Assert.That(await db.VideoStatsDailies.CountAsync(s => s.RunId == aborted.Id)).IsEqualTo(0);
        await Assert.That(await db.ChannelStatsDailies.CountAsync(s => s.RunId == aborted.Id)).IsEqualTo(0);
        await Assert.That(await db.VideoStatusHistories.CountAsync(h => h.Status == CollectionStatus.Untracked)).IsEqualTo(0);
    }

    [Test]
    public async Task RunAsync_SourceShrinksWithAllowShrink_SucceedsAndUntracksDroppedVideos()
    {
        await MigrateAsync();
        var youTube = CreateYouTube();
        await CreateService(SourceOf(Ids(1, 10)), youTube).RunAsync(CollectionRunTrigger.Manual);

        var run = await CreateService(SourceOf(Ids(1, 4)), youTube).RunAsync(CollectionRunTrigger.Manual, allowShrink: true);

        await Assert.That(run!.Status).IsEqualTo(CollectionRunStatus.Succeeded);
        await Assert.That(run.Error).IsNull();
        await using var db = CreateDb();
        await Assert.That(await db.Videos.CountAsync(v => v.Status == CollectionStatus.Untracked)).IsEqualTo(6);
        await Assert.That(run.UntrackedTransitionCount).IsEqualTo(6);
    }

    [Test]
    public async Task RunAsync_ShrinkExactlyAtThreshold_Succeeds()
    {
        await MigrateAsync();
        var youTube = CreateYouTube();
        await CreateService(SourceOf(Ids(1, 10)), youTube).RunAsync(CollectionRunTrigger.Manual);

        var run = await CreateService(SourceOf(Ids(1, 5)), youTube).RunAsync(CollectionRunTrigger.Manual);

        await Assert.That(run!.Status).IsEqualTo(CollectionRunStatus.Succeeded);
    }

    [Test]
    public async Task RunAsync_CustomShrinkThreshold_IsHonored()
    {
        await MigrateAsync();
        var youTube = CreateYouTube();
        await CreateService(SourceOf(Ids(1, 10)), youTube).RunAsync(CollectionRunTrigger.Manual);

        var run = await CreateService(SourceOf(Ids(1, 8)), youTube, new CollectionOptions { SourceShrinkThreshold = 0.9 })
            .RunAsync(CollectionRunTrigger.Manual);

        await Assert.That(run!.Status).IsEqualTo(CollectionRunStatus.Aborted);
    }

    [Test]
    public async Task RunAsync_ZeroSourceIds_AbortsEvenWithoutPreviousRun()
    {
        await MigrateAsync();

        var run = await CreateService(SourceOf(), CreateYouTube()).RunAsync(CollectionRunTrigger.Manual);

        await Assert.That(run!.Status).IsEqualTo(CollectionRunStatus.Aborted);
        await Assert.That(run.Error).IsNotNull();
        await using var db = CreateDb();
        await Assert.That((await db.CollectionRuns.SingleAsync()).Status).IsEqualTo(CollectionRunStatus.Aborted);
        await Assert.That(await db.Videos.CountAsync()).IsEqualTo(0);
    }

    [Test]
    public async Task RunAsync_AbortedRun_DoesNotBlockNextRunOrCountAsPrevious()
    {
        await MigrateAsync();
        var youTube = CreateYouTube();
        await CreateService(SourceOf(Ids(1, 10)), youTube).RunAsync(CollectionRunTrigger.Manual);
        await CreateService(SourceOf(Ids(1, 2)), youTube).RunAsync(CollectionRunTrigger.Manual); // Aborted

        // 비교 기준은 Aborted run(2개)이 아니라 직전 Succeeded run(10개)이다.
        var run = await CreateService(SourceOf(Ids(1, 4)), youTube).RunAsync(CollectionRunTrigger.Manual);

        await Assert.That(run!.Status).IsEqualTo(CollectionRunStatus.Aborted);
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
