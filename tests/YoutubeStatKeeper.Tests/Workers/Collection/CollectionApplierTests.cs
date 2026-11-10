using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Service.Workers;
using YoutubeStatKeeper.Service.Workers.Collection;
using static YoutubeStatKeeper.Tests.Workers.Collection.CollectionFixtures;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

/// <summary>
/// <see cref="CollectionApplier"/>가 스냅숏을 반영하고 run을 끝내는지 검증하는 테스트입니다.
/// </summary>
public class CollectionApplierTests : IDisposable
{
    // 테스트마다 새로 만드는 임시 데이터베이스
    private readonly TestDatabase database = new();

    /// <summary>
    /// 실제 기록기를 쓰는 반영기를 만듭니다.
    /// </summary>
    /// <param name="dbContext">반영할 DB 컨텍스트.</param>
    /// <returns>반영기.</returns>
    private static CollectionApplier CreateApplier(AppDbContext dbContext) => new(
        dbContext,
        new VideoWriter(dbContext, TimeProvider.System),
        new ChannelWriter(dbContext, TimeProvider.System),
        CreateLedger(dbContext),
        NullLogger<CollectionApplier>.Instance);

    /// <summary>
    /// 오늘 날짜의 Running run을 저장합니다.
    /// </summary>
    /// <param name="dbContext">DB 컨텍스트.</param>
    /// <returns>저장한 run.</returns>
    private static async Task<CollectionRun> SeedRunningAsync(AppDbContext dbContext)
    {
        var run = new CollectionRun
        {
            SnapshotDate = KstDate.DateOf(DateTime.UtcNow),
            Trigger = CollectionRunTrigger.Manual,
            Status = CollectionRunStatus.Running,
            StartedAt = DateTime.UtcNow,
        };
        dbContext.CollectionRuns.Add(run);
        await dbContext.SaveChangesAsync();
        return run;
    }

    /// <summary>
    /// 스냅숏을 반영해 행을 만들고 run을 집계와 함께 성공으로 끝내는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ApplyAsync_Snapshot_CreatesRowsAndMarksRunSucceeded()
    {
        // Arrange
        // 소스 3개 중 2개를 반환한 스냅숏을 준비합니다.
        await using AppDbContext dbContext = database.CreateContext();
        await dbContext.Database.MigrateAsync();
        CollectionRun run = await SeedRunningAsync(dbContext);
        var snapshot = new CollectionSnapshot(
            ["v1", "v2", "v3"],
            [Video("v1", "ch1"), Video("v2", "ch1")],
            [Channel("ch1")],
            QuotaUnits: 7);

        // Act
        // 반영합니다.
        await CreateApplier(dbContext).ApplyAsync(run, snapshot, CancellationToken.None);

        // Assert
        // run이 집계와 함께 성공으로 끝나고, 영상·채널과 통계 행이 생겨야 합니다.
        await using AppDbContext verifyContext = database.CreateContext();
        CollectionRun saved = await verifyContext.CollectionRuns.SingleAsync();
        await Assert.That(saved.Status).IsEqualTo(CollectionRunStatus.Succeeded);
        await Assert.That(saved.FinishedAt).IsNotNull();
        await Assert.That(saved.SourceCount).IsEqualTo(3);
        await Assert.That(saved.QuotaUnits).IsEqualTo(7);
        await Assert.That(saved.VideoCount).IsEqualTo(2);
        await Assert.That(saved.NewVideoCount).IsEqualTo(2);
        await Assert.That(saved.ChannelCount).IsEqualTo(1);
        await Assert.That(saved.NewChannelCount).IsEqualTo(1);
        await Assert.That(await verifyContext.Videos.CountAsync()).IsEqualTo(2);
        await Assert.That(await verifyContext.Channels.CountAsync()).IsEqualTo(1);
        await Assert.That(await verifyContext.VideoStatsDailies.CountAsync()).IsEqualTo(2);
        await Assert.That(await verifyContext.ChannelStatsDailies.CountAsync()).IsEqualTo(1);
    }

    /// <summary>
    /// 참조됐지만 반환되지 않은 기존 채널을 이용 불가로 바꾸는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ApplyAsync_ChannelNotInSnapshot_MarksExistingChannelUnavailable()
    {
        // Arrange
        // 기존 채널 ch1과, ch1을 참조하지만 채널은 반환하지 않은 스냅숏을 준비합니다.
        await using AppDbContext dbContext = database.CreateContext();
        await dbContext.Database.MigrateAsync();
        dbContext.Channels.Add(new Channel
        {
            ChannelId = "ch1",
            Metadata = new ChannelMetadata("Chan", null, null, null),
            Status = CollectionStatus.Available,
            UpdatedAt = DateTime.UtcNow,
        });
        await dbContext.SaveChangesAsync();
        CollectionRun run = await SeedRunningAsync(dbContext);
        var snapshot = new CollectionSnapshot(["v1"], [Video("v1", "ch1")], [], QuotaUnits: 2);

        // Act
        // 반영합니다.
        await CreateApplier(dbContext).ApplyAsync(run, snapshot, CancellationToken.None);

        // Assert
        // ch1이 이용 불가가 되고 전이 수가 기록돼야 합니다.
        await using AppDbContext verifyContext = database.CreateContext();
        Channel channel = await verifyContext.Channels.SingleAsync(c => c.ChannelId == "ch1");
        await Assert.That(channel.Status).IsEqualTo(CollectionStatus.Unavailable);
        CollectionRun saved = await verifyContext.CollectionRuns.SingleAsync();
        await Assert.That(saved.UnavailableTransitionCount).IsEqualTo(1);
        await Assert.That(saved.Status).IsEqualTo(CollectionRunStatus.Succeeded);
    }

    /// <summary>
    /// 반영 도중 다른 프로세스가 run을 실패로 정리했으면 예외로 끝나고 아무것도 커밋하지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ApplyAsync_RunFailedByAnotherProcess_ThrowsAndCommitsNothing()
    {
        // Arrange
        // Running run을 만든 뒤, 다른 연결에서 중단된 run으로 정리합니다.
        await using AppDbContext dbContext = database.CreateContext();
        await dbContext.Database.MigrateAsync();
        CollectionRun run = await SeedRunningAsync(dbContext);
        await using (AppDbContext otherContext = database.CreateContext())
        {
            await CreateLedger(otherContext).FailInterruptedAsync(CancellationToken.None);
        }
        var snapshot = new CollectionSnapshot(["v1"], [Video("v1", "ch1")], [Channel("ch1")], QuotaUnits: 2);

        // Act
        // 반영하면 예외가 나야 합니다.
        await Assert.That(async () => await CreateApplier(dbContext).ApplyAsync(run, snapshot, CancellationToken.None))
            .Throws<CollectionRunSupersededException>();

        // Assert
        // run은 실패로 남고, 영상·채널·통계는 하나도 저장되지 않아야 합니다.
        await using AppDbContext verifyContext = database.CreateContext();
        CollectionRun saved = await verifyContext.CollectionRuns.SingleAsync();
        await Assert.That(saved.Status).IsEqualTo(CollectionRunStatus.Failed);
        await Assert.That(await verifyContext.Videos.CountAsync()).IsEqualTo(0);
        await Assert.That(await verifyContext.Channels.CountAsync()).IsEqualTo(0);
        await Assert.That(await verifyContext.VideoStatsDailies.CountAsync()).IsEqualTo(0);
    }

    /// <summary>
    /// 테스트 프레임워크가 테스트를 마친 뒤 호출하며, 여기서는 임시 데이터베이스를 지웁니다.
    /// </summary>
    public void Dispose()
    {
        database.Dispose();
    }
}
