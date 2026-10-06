using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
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

public class CollectionPrefetchTests : IDisposable
{
    private const int VideoCount = 120;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"ysk-prefetch-{Guid.NewGuid():N}");
    private readonly string _dbPath;

    public CollectionPrefetchTests()
    {
        _dbPath = Path.Combine(_dir, "test.db");
    }

    [Test]
    public async Task RunAsync_PrefetchesExistingRowsInChunks_NotPerItem()
    {
        await SeedAsync();

        var counter = new SelectCounter();
        var db = CreateDb(counter);
        var service = CreateService(db, VideoCount);
        counter.Reset();

        await service.RunAsync(CollectionRunTrigger.Manual);

        // 120개 영상 = 3청크 × 2회(영상+통계) + 채널 1청크 × 2회 + 오늘자 정리 2회 = 10회.
        // 항목별 조회로 돌아가면 240회 이상이 된다.
        await Assert.That(counter.Selects <= 12).IsTrue();

        await using (var verify = CreateDb())
        {
            await Assert.That(await verify.Videos.CountAsync()).IsEqualTo(VideoCount);
            await Assert.That(await verify.VideoMetadataHistories.CountAsync()).IsEqualTo(0);

            var stats = await verify.VideoStatsDailies.FirstAsync(s => s.VideoId == VideoId(0));
            await Assert.That(stats.ViewCount).IsEqualTo(100);
            await Assert.That(stats.LikeCount).IsEqualTo(200);
        }
    }

    [Test]
    public async Task ChannelWriter_Upsert_IssuesOnlyPrefetchSelects()
    {
        var runId = await SeedAsync();

        var counter = new SelectCounter();
        await using var db = CreateDb(counter);
        var run = await db.CollectionRuns.SingleAsync(r => r.Id == runId);
        var writer = new ChannelWriter(db, TimeProvider.System);
        counter.Reset();

        var result = await writer.UpsertAsync([ChannelDtoFor()], run, CancellationToken.None);
        await db.SaveChangesAsync();

        // 채널 1회 + 오늘자 통계 1회
        await Assert.That(result.NewCount).IsEqualTo(0);
        await Assert.That(counter.Selects).IsEqualTo(2);

        await using (var verify = CreateDb())
        {
            await Assert.That(await verify.Channels.CountAsync()).IsEqualTo(1);

            var stats = await verify.ChannelStatsDailies.FirstAsync(s => s.ChannelId == "ch1");
            await Assert.That(stats.SubscriberCount).IsEqualTo(1000);
        }
    }

    private async Task<int> SeedAsync()
    {
        Directory.CreateDirectory(_dir);

        await using var db = CreateDb();
        await db.Database.MigrateAsync();

        // 통계 행의 RunId FK를 만족시키기 위한 시드 run
        var run = new CollectionRun
        {
            SnapshotDate = KstDate.DateOf(DateTime.UtcNow),
            Trigger = CollectionRunTrigger.Imported,
            Status = CollectionRunStatus.Succeeded,
            StartedAt = DateTime.UtcNow,
            FinishedAt = DateTime.UtcNow
        };
        db.CollectionRuns.Add(run);
        await db.SaveChangesAsync();

        for (var i = 0; i < VideoCount; i++)
        {
            db.Videos.Add(NewVideo(i));
            db.VideoStatsDailies.Add(new VideoStatsDaily
            {
                VideoId = VideoId(i),
                SnapshotDate = KstDate.DateOf(DateTime.UtcNow),
                ViewCount = 1,
                LikeCount = 1,
                CommentCount = 1,
                RunId = run.Id
            });
        }

        db.Channels.Add(new Channel
        {
            ChannelId = "ch1",
            Metadata = new ChannelMetadata("Chan", null, null, new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
            Status = CollectionStatus.Available,
            UpdatedAt = DateTime.UtcNow
        });
        db.ChannelStatsDailies.Add(new ChannelStatsDaily
        {
            ChannelId = "ch1",
            SnapshotDate = KstDate.DateOf(DateTime.UtcNow),
            SubscriberCount = 1,
            ViewCount = 1,
            VideoCount = 1,
            RunId = run.Id
        });

        await db.SaveChangesAsync();
        return run.Id;
    }

    private static CollectionService CreateService(AppDbContext db, int videoCount)
    {
        var source = Substitute.For<IVideoIdSource>();
        source.GetTrackedVideoIdsAsync(Arg.Any<CancellationToken>())
            .Returns(Enumerable.Range(0, videoCount).Select(VideoId).ToList());

        var youTube = Substitute.For<IYouTubeClient>();
        youTube.GetVideosAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(ci => ci.Arg<IReadOnlyList<string>>().Select(id => VideoDtoFor(int.Parse(id[3..]))).ToList());
        youTube.GetChannelsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns([ChannelDtoFor()]);

        return new CollectionService(
            db,
            new CollectionFetcher(source, youTube, new RetryPolicy(TimeProvider.System, NullLogger<RetryPolicy>.Instance), NullLogger<CollectionFetcher>.Instance),
            new CollectionApplier(db, new VideoWriter(db, TimeProvider.System), new ChannelWriter(db, TimeProvider.System), TimeProvider.System, NullLogger<CollectionApplier>.Instance),
            Options.Create(new CollectionOptions()),
            TimeProvider.System,
            NullLogger<CollectionService>.Instance);
    }

    private AppDbContext CreateDb(SelectCounter? counter = null)
    {
        var builder = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={_dbPath}");

        if (counter is not null)
            builder.AddInterceptors(counter);

        return new AppDbContext(builder.Options);
    }

    private static string VideoId(int i) => $"vid{i:D8}";

    private static Video NewVideo(int i) => new()
    {
        VideoId = VideoId(i),
        Metadata = VideoDtoFor(i).Metadata,
        Status = CollectionStatus.Available,
        UpdatedAt = DateTime.UtcNow
    };

    private static VideoDto VideoDtoFor(int i) => new(
        VideoId: VideoId(i),
        Metadata: new VideoMetadata(
            Title: $"Title {VideoId(i)}",
            ChannelId: "ch1",
            ChannelTitle: "Chan",
            PublishedAt: new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            DurationSeconds: 100,
            Tags: null,
            Description: null,
            CategoryId: null),
        ViewCount: 100,
        LikeCount: 200,
        CommentCount: 300);

    private static ChannelDto ChannelDtoFor() => new(
        ChannelId: "ch1",
        Metadata: new ChannelMetadata(
            Title: "Chan",
            Description: null,
            CustomUrl: null,
            PublishedAt: new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
        SubscriberCount: 1000,
        ViewCount: 2000,
        VideoCount: 30);

    private sealed class SelectCounter : DbCommandInterceptor
    {
        public int Selects { get; private set; }

        public void Reset() => Selects = 0;

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Count(command);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Count(command);
            return new ValueTask<InterceptionResult<DbDataReader>>(result);
        }

        private void Count(DbCommand command)
        {
            if (command.CommandText.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
                Selects++;
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }
}
