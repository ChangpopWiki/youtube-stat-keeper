using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.VideoSource;
using YoutubeStatKeeper.Core.YouTube;
using YoutubeStatKeeper.Service.Workers;
using YoutubeStatKeeper.Service.Workers.Collection;
using static YoutubeStatKeeper.Tests.Workers.Collection.CollectionFixtures;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

/// <summary>
/// <see cref="CollectionService"/>가 run을 시작·기록·중단하는 수명 주기를 검증하는 테스트입니다.
/// </summary>
public class CollectionServiceRunTests : IDisposable
{
    // 테스트마다 새로 만드는 임시 데이터베이스
    private readonly TestDatabase database = new();

    /// <summary>
    /// 새 DB 컨텍스트를 쓰는 수집 서비스를 만듭니다.
    /// </summary>
    /// <param name="source">영상 ID 소스.</param>
    /// <param name="youTube">YouTube 클라이언트.</param>
    /// <param name="options">수집 설정. 없으면 기본값입니다.</param>
    /// <param name="time">시계. 없으면 시스템 시계입니다.</param>
    /// <returns>수집 서비스.</returns>
    private CollectionService CreateService(
        IVideoIdSource source, IYouTubeClient youTube, CollectionOptions? options = null, TimeProvider? time = null) =>
        CollectionFixtures.CreateService(database.CreateContext(), source, youTube, options, time);

    /// <summary>
    /// 번호가 이어지는 영상 ID를 만듭니다.
    /// </summary>
    /// <param name="from">첫 번호.</param>
    /// <param name="count">개수.</param>
    /// <returns>영상 ID 배열.</returns>
    private static string[] Ids(int from, int count) =>
        Enumerable.Range(from, count).Select(i => $"vid{i:D8}").ToArray();

    /// <summary>
    /// 스냅숏 날짜가 KST 자정을 기준으로 바뀌는지 확인합니다.
    /// </summary>
    /// <param name="nowUtc">현재 UTC 시각.</param>
    /// <param name="expectedDate">기대하는 스냅숏 날짜.</param>
    [Test]
    [Arguments("2026-10-05T14:59:59Z", "2026-10-05")]
    [Arguments("2026-10-05T15:00:00Z", "2026-10-06")]
    public async Task RunAsync_SnapshotDate_FollowsKstMidnight(string nowUtc, string expectedDate)
    {
        // Arrange
        // 시각을 고정한 시계를 준비합니다.
        await database.MigrateAsync();
        var time = new FakeTimeProvider(DateTimeOffset.Parse(nowUtc));

        // Act
        // 수집합니다.
        CollectionRun? run = await CreateService(SourceOf("vid00000001"), YouTubeReturningAll(), time: time)
            .RunAsync(CollectionRunTrigger.Manual);

        // Assert
        // 스냅숏 날짜는 KST 날짜, 시작 시각은 고정 시각이어야 합니다.
        await Assert.That(run?.SnapshotDate).IsEqualTo(DateOnly.Parse(expectedDate));
        await Assert.That(run?.StartedAt).IsEqualTo(time.GetUtcNow().UtcDateTime);
    }

    /// <summary>
    /// 성공한 수집이 run 하나를 집계와 함께 남기는지 확인합니다.
    /// </summary>
    [Test]
    public async Task RunAsync_Success_RecordsSingleSucceededRunWithCounts()
    {
        // Arrange
        // 빈 스키마를 준비합니다.
        await database.MigrateAsync();

        // Act
        // 영상 두 개를 예약 수집합니다.
        await CreateService(SourceOf("vid00000001", "vid00000002"), YouTubeReturningAll())
            .RunAsync(CollectionRunTrigger.Scheduled);

        // Assert
        // 성공 run 하나와 집계가 남아야 합니다. 쿼터는 영상 1청크 + 채널 1청크입니다.
        await using AppDbContext dbContext = database.CreateContext();
        CollectionRun run = await dbContext.CollectionRuns.SingleAsync();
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
        await Assert.That(run.QuotaUnits).IsEqualTo(2);
    }

    /// <summary>
    /// 같은 날 두 번째 예약 수집은 건너뛰는지 확인합니다.
    /// </summary>
    [Test]
    public async Task RunAsync_SecondScheduledRunSameDay_IsSkipped()
    {
        // Arrange
        // 소스와 API 대역을 준비합니다.
        await database.MigrateAsync();
        IVideoIdSource source = SourceOf("vid00000001");
        IYouTubeClient youTube = YouTubeReturningAll();

        // Act
        // 예약 수집을 두 번 합니다.
        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Scheduled);
        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Scheduled);

        // Assert
        // run은 하나만 있어야 합니다.
        await using AppDbContext dbContext = database.CreateContext();
        await Assert.That(await dbContext.CollectionRuns.CountAsync()).IsEqualTo(1);
    }

    /// <summary>
    /// 채널 조회가 실패하면 run을 실패로 남기고 데이터는 저장하지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task RunAsync_ChannelFetchFails_RecordsFailedRunAndPersistsNoData()
    {
        // Arrange
        // 채널 조회가 항상 실패하게 합니다.
        await database.MigrateAsync();
        IYouTubeClient youTube = YouTubeReturningAll();
        youTube.GetChannelsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns<IReadOnlyList<ChannelDto>>(_ => throw new InvalidOperationException("boom"));

        // Act
        // 수집하면 예외가 나야 합니다.
        await Assert.That(async () => await CreateService(SourceOf("vid00000001"), youTube).RunAsync(CollectionRunTrigger.Manual))
            .Throws<InvalidOperationException>();

        // Assert
        // 실패 run만 있고 영상·통계는 없어야 합니다.
        await using AppDbContext dbContext = database.CreateContext();
        CollectionRun run = await dbContext.CollectionRuns.SingleAsync();
        await Assert.That(run.Status).IsEqualTo(CollectionRunStatus.Failed);
        await Assert.That(run.Error).IsNotNull();
        await Assert.That(run.FinishedAt).IsNotNull();
        await Assert.That(await dbContext.Videos.CountAsync()).IsEqualTo(0);
        await Assert.That(await dbContext.VideoStatsDailies.CountAsync()).IsEqualTo(0);
        await Assert.That(await dbContext.ChannelStatsDailies.CountAsync()).IsEqualTo(0);
    }

    /// <summary>
    /// 같은 날 다시 수집할 때 소스에서 빠진 영상의 오늘자 통계만 지우는지 확인합니다.
    /// </summary>
    [Test]
    public async Task RunAsync_ForcedRerunWithVideoDropped_RemovesOnlyItsStaleStatsRow()
    {
        // Arrange
        // API 대역을 준비합니다.
        await database.MigrateAsync();
        IYouTubeClient youTube = YouTubeReturningAll();

        // Act
        // 영상 두 개로 수집한 뒤 하나만으로 다시 수집합니다.
        await CreateService(SourceOf("vid00000001", "vid00000002"), youTube).RunAsync(CollectionRunTrigger.Manual);
        await CreateService(SourceOf("vid00000001"), youTube).RunAsync(CollectionRunTrigger.Manual);

        // Assert
        // 오늘자 통계는 남은 영상의 것 하나이고, 두 번째 run이 써야 합니다.
        await using AppDbContext dbContext = database.CreateContext();
        List<CollectionRun> runs = await dbContext.CollectionRuns.OrderBy(r => r.Id).ToListAsync();
        await Assert.That(runs.Count).IsEqualTo(2);
        List<VideoStatsDaily> stats = await dbContext.VideoStatsDailies
            .Where(s => s.SnapshotDate == runs[1].SnapshotDate)
            .ToListAsync();
        await Assert.That(stats.Count).IsEqualTo(1);
        await Assert.That(stats[0].VideoId).IsEqualTo("vid00000001");
        await Assert.That(stats[0].RunId).IsEqualTo(runs[1].Id);
    }

    /// <summary>
    /// 이용 불가였던 영상이 소스에서도 빠지면 추적 제외가 되는지 확인합니다.
    /// </summary>
    [Test]
    public async Task RunAsync_UnavailableThenRemovedFromSource_BecomesUntracked()
    {
        // Arrange
        // 영상 두 개를 수집해 둡니다.
        await database.MigrateAsync();
        IYouTubeClient youTube = YouTubeReturningAll();
        await CreateService(SourceOf("vid00000001", "vid00000002"), youTube).RunAsync(CollectionRunTrigger.Manual);

        // Act
        // v2를 소스에는 두되 API가 반환하지 않게 해서 수집합니다(이용 불가).
        youTube.GetVideosAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<IReadOnlyList<string>>()
                .Where(id => id != "vid00000002").Select(id => Video(id)).ToList());
        await CreateService(SourceOf("vid00000001", "vid00000002"), youTube).RunAsync(CollectionRunTrigger.Manual);
        CollectionStatus? afterUnavailable = await VideoStatusAsync("vid00000002");

        // v2가 소스에서도 빠진 뒤 수집합니다.
        await CreateService(SourceOf("vid00000001"), youTube).RunAsync(CollectionRunTrigger.Manual);
        CollectionStatus? afterRemoved = await VideoStatusAsync("vid00000002");

        // Assert
        // 이용 불가였다가, 소스에서도 빠진 뒤에는 추적 제외가 우선해야 합니다.
        await Assert.That(afterUnavailable).IsEqualTo(CollectionStatus.Unavailable);
        await Assert.That(afterRemoved).IsEqualTo(CollectionStatus.Untracked);
    }

    /// <summary>
    /// 다른 run이 실행 중이면 수동 수집이 실패하고 run을 더 만들지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task RunAsync_ManualWhileAnotherRunIsRunning_ThrowsAndLeavesNoExtraRun()
    {
        // Arrange
        // 실행 중인 run을 남겨 둡니다.
        await database.MigrateAsync();
        await using (AppDbContext seedContext = database.CreateContext())
        {
            seedContext.CollectionRuns.Add(new CollectionRun
            {
                SnapshotDate = KstDate.DateOf(DateTime.UtcNow),
                Trigger = CollectionRunTrigger.Scheduled,
                Status = CollectionRunStatus.Running,
                StartedAt = DateTime.UtcNow,
            });
            await seedContext.SaveChangesAsync();
        }

        // Act
        // 수동 수집하면 예외가 나야 합니다.
        CollectionService service = CreateService(SourceOf("vid00000001"), YouTubeReturningAll());
        await Assert.That(async () => await service.RunAsync(CollectionRunTrigger.Manual))
            .Throws<CollectionAlreadyRunningException>();

        // Assert
        // 기존 Running run 하나만 있어야 합니다.
        await using AppDbContext dbContext = database.CreateContext();
        CollectionRun run = await dbContext.CollectionRuns.SingleAsync();
        await Assert.That(run.Status).IsEqualTo(CollectionRunStatus.Running);
    }

    /// <summary>
    /// 수집 도중 다른 프로세스(재기동한 상주 서비스)가 run을 중단된 것으로 정리하면, 예외로 끝나고 아무것도 반영하지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task RunAsync_RunFailedByAnotherProcessDuringFetch_ThrowsAndAppliesNothing()
    {
        // Arrange
        // 영상 조회 도중 다른 연결에서 남은 Running run을 정리하게 합니다.
        await database.MigrateAsync();
        IYouTubeClient youTube = YouTubeReturningAll();
        youTube.GetVideosAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                await using AppDbContext otherContext = database.CreateContext();
                await CreateLedger(otherContext).FailInterruptedAsync(CancellationToken.None);
                return (IReadOnlyList<VideoDto>)call.Arg<IReadOnlyList<string>>().Select(id => Video(id)).ToList();
            });

        // Act
        // 수집하면 예외가 나야 합니다.
        await Assert.That(async () => await CreateService(SourceOf("vid00000001"), youTube).RunAsync(CollectionRunTrigger.Manual))
            .Throws<CollectionRunSupersededException>();

        // Assert
        // 먼저 기록된 실패가 그대로 남고, 영상·통계는 없어야 합니다.
        await using AppDbContext dbContext = database.CreateContext();
        CollectionRun run = await dbContext.CollectionRuns.SingleAsync();
        await Assert.That(run.Status).IsEqualTo(CollectionRunStatus.Failed);
        await Assert.That(run.Error).IsEqualTo("프로세스 종료로 중단됨");
        await Assert.That(await dbContext.Videos.CountAsync()).IsEqualTo(0);
        await Assert.That(await dbContext.VideoStatsDailies.CountAsync()).IsEqualTo(0);
    }

    /// <summary>
    /// Imported 계기로는 수집을 시작할 수 없는지 확인합니다.
    /// </summary>
    [Test]
    public async Task RunAsync_ImportedTrigger_ThrowsArgumentOutOfRange()
    {
        // Arrange
        // 빈 스키마를 준비합니다.
        await database.MigrateAsync();

        // Act
        // Imported로 수집하면 예외가 나야 합니다.
        CollectionService service = CreateService(SourceOf("vid00000001"), YouTubeReturningAll());
        await Assert.That(async () => await service.RunAsync(CollectionRunTrigger.Imported))
            .Throws<ArgumentOutOfRangeException>();

        // Assert
        // run이 생기지 않아야 합니다.
        await using AppDbContext dbContext = database.CreateContext();
        await Assert.That(await dbContext.CollectionRuns.CountAsync()).IsEqualTo(0);
    }

    /// <summary>
    /// 소스가 하한 아래로 줄면 run을 중단하고 아무것도 반영하지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task RunAsync_SourceShrinksBelowThreshold_AbortsAndAppliesNothing()
    {
        // Arrange
        // 영상 10개로 한 번 성공해 둡니다.
        await database.MigrateAsync();
        IYouTubeClient youTube = YouTubeReturningAll();
        await CreateService(SourceOf(Ids(1, 10)), youTube).RunAsync(CollectionRunTrigger.Manual);

        // Act
        // 4개로 줄어든 소스로 수집합니다.
        CollectionRun? run = await CreateService(SourceOf(Ids(1, 4)), youTube).RunAsync(CollectionRunTrigger.Manual);

        // Assert
        // 두 번째 run이 중단으로 기록되고, 이전 데이터는 그대로여야 합니다.
        // 소스에서 빠진 영상도 추적 제외로 바뀌지 않고, 이번 run의 통계 행도 없어야 합니다.
        await Assert.That(run).IsNotNull();
        await using AppDbContext dbContext = database.CreateContext();
        List<CollectionRun> runs = await dbContext.CollectionRuns.OrderBy(r => r.Id).ToListAsync();
        await Assert.That(runs.Count).IsEqualTo(2);
        CollectionRun aborted = runs[1];
        await Assert.That(aborted.Id).IsEqualTo(run?.Id);
        await Assert.That(aborted.Status).IsEqualTo(CollectionRunStatus.Aborted);
        await Assert.That(aborted.Error).IsNotNull();
        await Assert.That(aborted.FinishedAt).IsNotNull();
        await Assert.That(aborted.SourceCount).IsEqualTo(4);
        await Assert.That(aborted.VideoCount).IsEqualTo(4);
        await Assert.That(aborted.QuotaUnits).IsGreaterThan(0);
        await Assert.That(aborted.UntrackedTransitionCount).IsEqualTo(0);
        await Assert.That(await dbContext.Videos.CountAsync(v => v.Status == CollectionStatus.Untracked)).IsEqualTo(0);
        await Assert.That(await dbContext.VideoStatsDailies.CountAsync(s => s.RunId == aborted.Id)).IsEqualTo(0);
        await Assert.That(await dbContext.ChannelStatsDailies.CountAsync(s => s.RunId == aborted.Id)).IsEqualTo(0);
        await Assert.That(await dbContext.VideoStatusHistories.CountAsync(h => h.Status == CollectionStatus.Untracked))
            .IsEqualTo(0);
    }

    /// <summary>
    /// 우회를 요청하면 줄어든 소스를 반영해 빠진 영상을 추적 제외하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task RunAsync_SourceShrinksWithAllowShrink_SucceedsAndUntracksDroppedVideos()
    {
        // Arrange
        // 영상 10개로 한 번 성공해 둡니다.
        await database.MigrateAsync();
        IYouTubeClient youTube = YouTubeReturningAll();
        await CreateService(SourceOf(Ids(1, 10)), youTube).RunAsync(CollectionRunTrigger.Manual);

        // Act
        // 4개로 줄어든 소스를 우회 요청과 함께 수집합니다.
        CollectionRun? run = await CreateService(SourceOf(Ids(1, 4)), youTube)
            .RunAsync(CollectionRunTrigger.Manual, allowShrink: true);

        // Assert
        // 성공하고 빠진 6개가 추적 제외여야 합니다.
        await Assert.That(run?.Status).IsEqualTo(CollectionRunStatus.Succeeded);
        await Assert.That(run?.Error).IsNull();
        await using AppDbContext dbContext = database.CreateContext();
        await Assert.That(await dbContext.Videos.CountAsync(v => v.Status == CollectionStatus.Untracked)).IsEqualTo(6);
        await Assert.That(run?.UntrackedTransitionCount).IsEqualTo(6);
    }

    /// <summary>
    /// 정확히 하한까지 줄면 성공하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task RunAsync_ShrinkExactlyAtThreshold_Succeeds()
    {
        // Arrange
        // 영상 10개로 한 번 성공해 둡니다.
        await database.MigrateAsync();
        IYouTubeClient youTube = YouTubeReturningAll();
        await CreateService(SourceOf(Ids(1, 10)), youTube).RunAsync(CollectionRunTrigger.Manual);

        // Act
        // 5개(절반)로 수집합니다.
        CollectionRun? run = await CreateService(SourceOf(Ids(1, 5)), youTube).RunAsync(CollectionRunTrigger.Manual);

        // Assert
        // 성공해야 합니다.
        await Assert.That(run?.Status).IsEqualTo(CollectionRunStatus.Succeeded);
    }

    /// <summary>
    /// 설정한 하한 비율을 따르는지 확인합니다.
    /// </summary>
    [Test]
    public async Task RunAsync_CustomShrinkThreshold_IsHonored()
    {
        // Arrange
        // 영상 10개로 한 번 성공해 둡니다.
        await database.MigrateAsync();
        IYouTubeClient youTube = YouTubeReturningAll();
        await CreateService(SourceOf(Ids(1, 10)), youTube).RunAsync(CollectionRunTrigger.Manual);

        // Act
        // 하한 0.9에서 8개로 수집합니다.
        CollectionRun? run = await CreateService(SourceOf(Ids(1, 8)), youTube, new CollectionOptions { SourceShrinkThreshold = 0.9 })
            .RunAsync(CollectionRunTrigger.Manual);

        // Assert
        // 중단돼야 합니다.
        await Assert.That(run?.Status).IsEqualTo(CollectionRunStatus.Aborted);
    }

    /// <summary>
    /// 소스가 비면 직전 run이 없어도 중단하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task RunAsync_ZeroSourceIds_AbortsEvenWithoutPreviousRun()
    {
        // Arrange
        // 빈 스키마를 준비합니다.
        await database.MigrateAsync();

        // Act
        // 빈 소스로 수집합니다.
        CollectionRun? run = await CreateService(SourceOf(), YouTubeReturningAll()).RunAsync(CollectionRunTrigger.Manual);

        // Assert
        // 중단 run 하나만 있고 영상은 없어야 합니다.
        await Assert.That(run?.Status).IsEqualTo(CollectionRunStatus.Aborted);
        await Assert.That(run?.Error).IsNotNull();
        await using AppDbContext dbContext = database.CreateContext();
        await Assert.That((await dbContext.CollectionRuns.SingleAsync()).Status).IsEqualTo(CollectionRunStatus.Aborted);
        await Assert.That(await dbContext.Videos.CountAsync()).IsEqualTo(0);
    }

    /// <summary>
    /// 중단된 run은 다음 run을 막지 않고, 비교 기준으로도 쓰지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task RunAsync_AbortedRun_DoesNotBlockNextRunOrCountAsPrevious()
    {
        // Arrange
        // 10개로 성공한 뒤 2개로 중단된 run을 남깁니다.
        await database.MigrateAsync();
        IYouTubeClient youTube = YouTubeReturningAll();
        await CreateService(SourceOf(Ids(1, 10)), youTube).RunAsync(CollectionRunTrigger.Manual);
        await CreateService(SourceOf(Ids(1, 2)), youTube).RunAsync(CollectionRunTrigger.Manual);

        // Act
        // 4개로 수집합니다.
        CollectionRun? run = await CreateService(SourceOf(Ids(1, 4)), youTube).RunAsync(CollectionRunTrigger.Manual);

        // Assert
        // 비교 기준이 중단 run(2개)이 아니라 직전 성공 run(10개)이므로 중단돼야 합니다.
        await Assert.That(run?.Status).IsEqualTo(CollectionRunStatus.Aborted);
    }

    /// <summary>
    /// 영상의 현재 수집 상태를 새 컨텍스트로 읽습니다.
    /// </summary>
    /// <param name="videoId">영상 ID.</param>
    /// <returns>수집 상태. 영상이 없으면 null.</returns>
    private async Task<CollectionStatus?> VideoStatusAsync(string videoId)
    {
        await using AppDbContext dbContext = database.CreateContext();
        Video? video = await dbContext.Videos.FindAsync([videoId]);
        return video?.Status;
    }

    /// <summary>
    /// 테스트 프레임워크가 테스트를 마친 뒤 호출하며, 여기서는 임시 데이터베이스를 지웁니다.
    /// </summary>
    public void Dispose()
    {
        database.Dispose();
    }
}
