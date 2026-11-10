using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NSubstitute;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.YouTube;
using YoutubeStatKeeper.Service.Workers;
using YoutubeStatKeeper.Service.Workers.Collection;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

/// <summary>
/// 수집이 기존 행을 항목별이 아니라 묶음으로 미리 읽는지 SELECT 수로 검증하는 테스트입니다.
/// </summary>
public class CollectionPrefetchTests : IDisposable
{
    // 미리 넣어 둘 영상 수(API 청크 3개 분량)
    private const int VideoCount = 120;

    // 테스트마다 새로 만드는 임시 데이터베이스
    private readonly TestDatabase database = new();

    /// <summary>
    /// 전체 수집이 묶음 조회만 하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task RunAsync_ExistingRows_PrefetchesInChunksNotPerItem()
    {
        // Arrange
        // 기존 영상 120개와 SELECT를 세는 컨텍스트로 서비스를 준비합니다.
        await SeedAsync();
        var counter = new SelectCounter();
        await using AppDbContext dbContext = database.CreateContext(counter);
        CollectionService service = CreateService(dbContext);
        counter.Reset();

        // Act
        // 수집합니다.
        await service.RunAsync(CollectionRunTrigger.Manual);

        // Assert
        // 기존 행은 DB 묶음(500개) 하나로 읽으므로 영상·통계 2회 + 채널·통계 2회 + 직전 성공 run 1회 + 추적 제외 후보 2회 = 7회입니다.
        // 항목별 조회로 돌아가면 240회 이상이 됩니다.
        await Assert.That(counter.Selects <= 12).IsTrue();
        await using AppDbContext verifyContext = database.CreateContext();
        await Assert.That(await verifyContext.Videos.CountAsync()).IsEqualTo(VideoCount);
        await Assert.That(await verifyContext.VideoMetadataHistories.CountAsync()).IsEqualTo(0);
        VideoStatsDaily stats = await verifyContext.VideoStatsDailies.FirstAsync(s => s.VideoId == VideoId(0));
        await Assert.That(stats.ViewCount).IsEqualTo(100);
        await Assert.That(stats.LikeCount).IsEqualTo(200);
    }

    /// <summary>
    /// 채널 반영이 미리 읽기 SELECT 두 번만 하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ChannelWriterUpsertAsync_ExistingChannel_IssuesOnlyPrefetchSelects()
    {
        // Arrange
        // 기존 채널과 SELECT를 세는 컨텍스트로 기록기를 준비합니다.
        int runId = await SeedAsync();
        var counter = new SelectCounter();
        await using AppDbContext dbContext = database.CreateContext(counter);
        CollectionRun run = await dbContext.CollectionRuns.SingleAsync(r => r.Id == runId);
        var writer = new ChannelWriter(dbContext, TimeProvider.System);
        counter.Reset();

        // Act
        // 채널을 반영합니다.
        UpsertResult result = await writer.UpsertAsync([ChannelDtoFor()], run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Assert
        // 채널 1회 + 오늘자 통계 1회만 조회하고, 통계가 새 값이어야 합니다.
        await Assert.That(result.NewCount).IsEqualTo(0);
        await Assert.That(counter.Selects).IsEqualTo(2);
        await using AppDbContext verifyContext = database.CreateContext();
        await Assert.That(await verifyContext.Channels.CountAsync()).IsEqualTo(1);
        ChannelStatsDaily stats = await verifyContext.ChannelStatsDailies.FirstAsync(s => s.ChannelId == "ch1");
        await Assert.That(stats.SubscriberCount).IsEqualTo(1000);
    }

    /// <summary>
    /// 영상 120개와 채널 하나, 그 오늘자 통계를 미리 넣습니다.
    /// </summary>
    /// <returns>통계 행이 가리키는 시드 run의 ID.</returns>
    private async Task<int> SeedAsync()
    {
        // 스키마를 만듭니다.
        await using AppDbContext dbContext = database.CreateContext();
        await dbContext.Database.MigrateAsync();

        // 통계 행의 RunId 외래 키를 만족시킬 시드 run을 넣습니다.
        var run = new CollectionRun
        {
            SnapshotDate = KstDate.DateOf(DateTime.UtcNow),
            Trigger = CollectionRunTrigger.Imported,
            Status = CollectionRunStatus.Succeeded,
            StartedAt = DateTime.UtcNow,
            FinishedAt = DateTime.UtcNow
        };
        dbContext.CollectionRuns.Add(run);
        await dbContext.SaveChangesAsync();

        // 영상과 오늘자 통계를 넣습니다.
        for (int i = 0; i < VideoCount; i++)
        {
            dbContext.Videos.Add(NewVideo(i));
            dbContext.VideoStatsDailies.Add(new VideoStatsDaily
            {
                VideoId = VideoId(i),
                SnapshotDate = KstDate.DateOf(DateTime.UtcNow),
                ViewCount = 1,
                LikeCount = 1,
                CommentCount = 1,
                RunId = run.Id
            });
        }

        // 채널과 오늘자 통계를 넣습니다.
        dbContext.Channels.Add(new Channel
        {
            ChannelId = "ch1",
            Metadata = new ChannelMetadata("Chan", null, null, new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
            Status = CollectionStatus.Available,
            UpdatedAt = DateTime.UtcNow
        });
        dbContext.ChannelStatsDailies.Add(new ChannelStatsDaily
        {
            ChannelId = "ch1",
            SnapshotDate = KstDate.DateOf(DateTime.UtcNow),
            SubscriberCount = 1,
            ViewCount = 1,
            VideoCount = 1,
            RunId = run.Id
        });

        // 저장하고 시드 run의 ID를 돌려줍니다.
        await dbContext.SaveChangesAsync();
        return run.Id;
    }

    /// <summary>
    /// 시드와 같은 영상·채널을 새 통계로 돌려주는 대역으로 수집 서비스를 만듭니다.
    /// </summary>
    /// <param name="dbContext">서비스가 쓸 DB 컨텍스트.</param>
    /// <returns>수집 서비스.</returns>
    private static CollectionService CreateService(AppDbContext dbContext)
    {
        var youTube = Substitute.For<IYouTubeClient>();
        youTube.GetVideosAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<IReadOnlyList<string>>().Select(id => VideoDtoFor(int.Parse(id[3..]))).ToList());
        youTube.GetChannelsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns([ChannelDtoFor()]);

        return CollectionFixtures.CreateService(
            dbContext, CollectionFixtures.SourceOf(Enumerable.Range(0, VideoCount).Select(VideoId)), youTube);
    }

    /// <summary>
    /// 번호로 영상 ID를 만듭니다.
    /// </summary>
    /// <param name="index">영상 번호.</param>
    /// <returns>11자 영상 ID.</returns>
    private static string VideoId(int index) => $"vid{index:D8}";

    /// <summary>
    /// 시드용 영상 엔티티를 만듭니다.
    /// </summary>
    /// <param name="index">영상 번호.</param>
    /// <returns>영상 엔티티.</returns>
    private static Video NewVideo(int index) => new()
    {
        VideoId = VideoId(index),
        Metadata = VideoDtoFor(index).Metadata,
        Status = CollectionStatus.Available,
        UpdatedAt = DateTime.UtcNow
    };

    /// <summary>
    /// 시드와 메타데이터는 같고 통계만 다른 영상 데이터를 만듭니다.
    /// </summary>
    /// <param name="index">영상 번호.</param>
    /// <returns>영상 데이터.</returns>
    private static VideoDto VideoDtoFor(int index) => new(
        VideoId: VideoId(index),
        Metadata: new VideoMetadata(
            Title: $"Title {VideoId(index)}",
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

    /// <summary>
    /// 시드와 메타데이터는 같고 통계만 다른 채널 데이터를 만듭니다.
    /// </summary>
    /// <returns>채널 데이터.</returns>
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

    /// <summary>
    /// 실행된 SELECT 명령 수를 세는 명령 인터셉터입니다.
    /// </summary>
    private sealed class SelectCounter : DbCommandInterceptor
    {
        /// <summary>
        /// 지금까지 센 SELECT 수를 가져옵니다.
        /// </summary>
        public int Selects { get; private set; }

        /// <summary>
        /// 센 수를 0으로 되돌립니다.
        /// </summary>
        public void Reset() => Selects = 0;

        /// <summary>
        /// EF Core가 동기 읽기 명령을 실행하기 전에 호출하며, 여기서는 SELECT면 셉니다.
        /// </summary>
        /// <param name="command">실행할 명령.</param>
        /// <param name="eventData">명령 이벤트 정보.</param>
        /// <param name="result">가로채기 결과.</param>
        /// <returns>받은 결과 그대로.</returns>
        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Count(command);
            return result;
        }

        /// <summary>
        /// EF Core가 비동기 읽기 명령을 실행하기 전에 호출하며, 여기서는 SELECT면 셉니다.
        /// </summary>
        /// <param name="command">실행할 명령.</param>
        /// <param name="eventData">명령 이벤트 정보.</param>
        /// <param name="result">가로채기 결과.</param>
        /// <param name="cancellationToken">취소 토큰.</param>
        /// <returns>받은 결과 그대로.</returns>
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Count(command);
            return new ValueTask<InterceptionResult<DbDataReader>>(result);
        }

        /// <summary>
        /// 명령이 SELECT면 수를 늘립니다.
        /// </summary>
        /// <param name="command">실행할 명령.</param>
        private void Count(DbCommand command)
        {
            if (command.CommandText.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
                Selects++;
        }
    }

    /// <summary>
    /// 테스트 프레임워크가 테스트를 마친 뒤 호출하며, 여기서는 임시 데이터베이스를 지웁니다.
    /// </summary>
    public void Dispose()
    {
        database.Dispose();
    }
}
