using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using YoutubeStatKeeper.Service;
using YoutubeStatKeeper.Service.Data;
using YoutubeStatKeeper.Service.Models;
using YoutubeStatKeeper.Service.Pipeline;
using static YoutubeStatKeeper.Tests.Pipeline.PipelineFixtures;

namespace YoutubeStatKeeper.Tests.Pipeline;

/// <summary>
/// <see cref="Applier"/>가 수집 결과를 반영하고 run을 끝내는지 검증하는 테스트입니다.
/// </summary>
public class ApplierTests : IDisposable
{
    // 테스트마다 새로 만드는 임시 데이터베이스
    private readonly TestDatabase database = new();

    /// <summary>
    /// 실제 기록기를 쓰는 반영기를 만듭니다.
    /// </summary>
    /// <param name="dbContext">반영할 DB 컨텍스트.</param>
    /// <returns>반영기.</returns>
    private static Applier CreateApplier(AppDbContext dbContext) => new(
        dbContext,
        new VideoWriter(dbContext, TimeProvider.System),
        new ChannelWriter(dbContext, TimeProvider.System),
        CreateRunStore(dbContext),
        NullLogger<Applier>.Instance);

    /// <summary>
    /// 수집 결과를 반영해 행을 만들고 run을 집계와 함께 성공으로 끝내는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ApplyAsync_FetchResult_CreatesRowsAndMarksRunSucceeded()
    {
        // Arrange
        // 소스 3개 중 2개를 반환한 수집 결과를 준비합니다.
        await using AppDbContext dbContext = database.CreateContext();
        Run run = await SeedRunningRunAsync(dbContext);
        var fetchResult = new FetchResult(
            ["v1", "v2", "v3"],
            [Video("v1", "ch1"), Video("v2", "ch1")],
            [Channel("ch1")],
            QuotaUnits: 7);

        // Act
        // 반영합니다.
        await CreateApplier(dbContext).ApplyAsync(run, fetchResult, CancellationToken.None);

        // Assert
        // run이 집계와 함께 성공으로 끝나고, 영상·채널과 통계 행이 생겨야 합니다.
        await using AppDbContext verifyContext = database.CreateContext();
        Run saved = await verifyContext.Runs.SingleAsync();
        await Assert.That(saved.Status).IsEqualTo(RunStatus.Succeeded);
        await Assert.That(saved.FinishedAt).IsNotNull();
        await Assert.That(saved.SourceCount).IsEqualTo(3);
        await Assert.That(saved.QuotaUnits).IsEqualTo(7);
        await Assert.That(saved.VideoCount).IsEqualTo(2);
        await Assert.That(saved.NewVideoCount).IsEqualTo(2);
        await Assert.That(saved.ChannelCount).IsEqualTo(1);
        await Assert.That(saved.NewChannelCount).IsEqualTo(1);
        await Assert.That(await verifyContext.Videos.CountAsync()).IsEqualTo(2);
        await Assert.That(await verifyContext.Channels.CountAsync()).IsEqualTo(1);
        await Assert.That(await verifyContext.VideoStatsHistories.CountAsync()).IsEqualTo(2);
        await Assert.That(await verifyContext.ChannelStatsHistories.CountAsync()).IsEqualTo(1);
    }

    /// <summary>
    /// 참조됐지만 반환되지 않은 기존 채널을 이용 불가로 바꾸는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ApplyAsync_ChannelNotInFetchResult_MarksExistingChannelUnavailable()
    {
        // Arrange
        // 기존 채널 ch1과, ch1을 참조하지만 채널은 반환하지 않은 수집 결과를 준비합니다.
        await using AppDbContext dbContext = database.CreateContext();
        await dbContext.Database.MigrateAsync();
        dbContext.Channels.Add(new Channel
        {
            ChannelId = "ch1",
            Metadata = new ChannelMetadata("Chan", null, null, null),
            Status = TrackingStatus.Available,
            UpdatedAt = DateTime.UtcNow,
        });
        await dbContext.SaveChangesAsync();
        Run run = await SeedRunningRunAsync(dbContext);
        var fetchResult = new FetchResult(["v1"], [Video("v1", "ch1")], [], QuotaUnits: 2);

        // Act
        // 반영합니다.
        await CreateApplier(dbContext).ApplyAsync(run, fetchResult, CancellationToken.None);

        // Assert
        // ch1이 이용 불가가 되고 전이 수가 기록돼야 합니다.
        await using AppDbContext verifyContext = database.CreateContext();
        Channel channel = await verifyContext.Channels.SingleAsync(c => c.ChannelId == "ch1");
        await Assert.That(channel.Status).IsEqualTo(TrackingStatus.Unavailable);
        Run saved = await verifyContext.Runs.SingleAsync();
        await Assert.That(saved.UnavailableTransitionCount).IsEqualTo(1);
        await Assert.That(saved.Status).IsEqualTo(RunStatus.Succeeded);
    }

    /// <summary>
    /// 반영 도중 다른 프로세스가 run을 실패로 정리했으면 예외로 끝나고 아무것도 커밋하지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ApplyAsync_RunFailedByAnotherProcess_ThrowsAndCommitsNothing()
    {
        // Arrange
        // Running run을 만든 뒤, 다른 연결에서 비정상 종료로 남은 run으로 정리합니다.
        await using AppDbContext dbContext = database.CreateContext();
        Run run = await SeedRunningRunAsync(dbContext);
        await using (AppDbContext otherContext = database.CreateContext())
        {
            await CreateRunStore(otherContext).FailInterruptedAsync(CancellationToken.None);
        }
        var fetchResult = new FetchResult(["v1"], [Video("v1", "ch1")], [Channel("ch1")], QuotaUnits: 2);

        // Act
        // 반영하면 예외가 나야 합니다.
        await Assert.That(async () => await CreateApplier(dbContext).ApplyAsync(run, fetchResult, CancellationToken.None))
            .Throws<RunAlreadyFinishedException>();

        // Assert
        // run은 실패로 남고, 영상·채널·통계는 하나도 저장되지 않아야 합니다.
        await using AppDbContext verifyContext = database.CreateContext();
        Run saved = await verifyContext.Runs.SingleAsync();
        await Assert.That(saved.Status).IsEqualTo(RunStatus.Failed);
        await Assert.That(await verifyContext.Videos.CountAsync()).IsEqualTo(0);
        await Assert.That(await verifyContext.Channels.CountAsync()).IsEqualTo(0);
        await Assert.That(await verifyContext.VideoStatsHistories.CountAsync()).IsEqualTo(0);
    }

    /// <summary>
    /// 반영이 실패하면 추적 중이던 변경분을 버려, 같은 DB 컨텍스트로 뒤따르는 저장에 섞이지 않게 하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ApplyAsync_Fails_DiscardsPendingChanges()
    {
        // Arrange
        // Running run을 만든 뒤, 다른 연결에서 비정상 종료로 남은 run으로 정리해 반영이 실패하게 합니다.
        await using AppDbContext dbContext = database.CreateContext();
        Run run = await SeedRunningRunAsync(dbContext);
        await using (AppDbContext otherContext = database.CreateContext())
        {
            await CreateRunStore(otherContext).FailInterruptedAsync(CancellationToken.None);
        }
        var fetchResult = new FetchResult(["v1"], [Video("v1", "ch1")], [Channel("ch1")], QuotaUnits: 2);

        // Act
        // 반영이 실패한 뒤 같은 컨텍스트로 저장합니다.
        await Assert.That(async () => await CreateApplier(dbContext).ApplyAsync(run, fetchResult, CancellationToken.None))
            .Throws<RunAlreadyFinishedException>();
        await dbContext.SaveChangesAsync();

        // Assert
        // 추적 중인 변경분이 없고, 영상·채널도 저장되지 않아야 합니다.
        await Assert.That(dbContext.ChangeTracker.HasChanges()).IsFalse();
        await using AppDbContext verifyContext = database.CreateContext();
        await Assert.That(await verifyContext.Videos.CountAsync()).IsEqualTo(0);
        await Assert.That(await verifyContext.Channels.CountAsync()).IsEqualTo(0);
    }

    /// <summary>
    /// 테스트 프레임워크가 테스트를 마친 뒤 호출하며, 여기서는 임시 데이터베이스를 지웁니다.
    /// </summary>
    public void Dispose()
    {
        database.Dispose();
    }
}
