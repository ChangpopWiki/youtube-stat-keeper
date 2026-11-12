using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using YoutubeStatKeeper.Service.Data;
using YoutubeStatKeeper.Service.Models;
using YoutubeStatKeeper.Service.Pipeline;
using static YoutubeStatKeeper.Tests.Pipeline.PipelineFixtures;

namespace YoutubeStatKeeper.Tests.Pipeline;

/// <summary>
/// <see cref="RunStore"/>가 run을 조회하고, Running에서만 종료 전이를 기록하는지 검증하는 테스트입니다.
/// </summary>
public class RunStoreTests : IDisposable
{
    // 테스트에 쓰는 스냅숏 날짜와 고정 시각
    private static readonly DateOnly Today = new(2026, 10, 6);
    private static readonly DateTimeOffset Now = new(2026, 10, 5, 15, 30, 0, TimeSpan.Zero);

    // 테스트마다 새로 만드는 임시 데이터베이스
    private readonly TestDatabase database = new();

    // 시각을 고정한 시계
    private readonly FakeTimeProvider time = new(Now);

    /// <summary>
    /// 이미 끝난 run을 저장합니다.
    /// </summary>
    /// <param name="snapshotDate">스냅숏 날짜(KST).</param>
    /// <param name="status">끝난 상태.</param>
    /// <param name="startedAt">시작한 UTC 시각.</param>
    /// <returns>저장한 run의 ID.</returns>
    private async Task<int> SeedFinishedAsync(DateOnly snapshotDate, RunStatus status, DateTime startedAt)
    {
        await using AppDbContext dbContext = database.CreateContext();
        var run = new Run
        {
            SnapshotDate = snapshotDate,
            Trigger = RunTrigger.Scheduled,
            Status = status,
            StartedAt = startedAt,
            FinishedAt = startedAt.AddMinutes(1)
        };
        dbContext.Runs.Add(run);
        await dbContext.SaveChangesAsync();
        return run.Id;
    }

    /// <summary>
    /// 다른 프로세스가 한 것처럼, 별도 연결에서 남은 Running run을 실패로 정리합니다.
    /// </summary>
    /// <returns>정리하면 완료되는 작업.</returns>
    private async Task FailInterruptedFromAnotherConnectionAsync()
    {
        await using AppDbContext otherContext = database.CreateContext();
        await CreateRunStore(otherContext, time).FailInterruptedAsync(CancellationToken.None);
    }

    /// <summary>
    /// DB에 저장된 run을 새 연결로 읽습니다.
    /// </summary>
    /// <param name="runId">읽을 run의 ID.</param>
    /// <returns>저장된 run.</returns>
    private async Task<Run> ReadRunAsync(int runId)
    {
        await using AppDbContext dbContext = database.CreateContext();
        return await dbContext.Runs.AsNoTracking().SingleAsync(r => r.Id == runId);
    }

    /// <summary>
    /// 실행 중인 run이 없으면 주어진 날짜·계기와 현재 시각으로 Running run을 저장하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task StartAsync_NoRunningRun_SavesRunningRun()
    {
        // Arrange
        // 빈 스키마를 준비합니다.
        await database.MigrateAsync();
        await using AppDbContext dbContext = database.CreateContext();

        // Act
        // run을 시작합니다.
        Run run = await CreateRunStore(dbContext, time)
            .StartAsync(Today, RunTrigger.Manual, CancellationToken.None);

        // Assert
        // Running run이 저장돼야 합니다.
        Run saved = await ReadRunAsync(run.Id);
        await Assert.That(saved.Status).IsEqualTo(RunStatus.Running);
        await Assert.That(saved.SnapshotDate).IsEqualTo(Today);
        await Assert.That(saved.Trigger).IsEqualTo(RunTrigger.Manual);
        await Assert.That(saved.StartedAt).IsEqualTo(Now.UtcDateTime);
        await Assert.That(saved.FinishedAt).IsNull();
    }

    /// <summary>
    /// 다른 run이 실행 중이면 예외를 던지고 run을 더 만들지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task StartAsync_AnotherRunRunning_ThrowsAndAddsNoRun()
    {
        // Arrange
        // 다른 연결에서 run을 시작해 둡니다.
        await database.MigrateAsync();
        await using AppDbContext firstContext = database.CreateContext();
        await CreateRunStore(firstContext, time).StartAsync(Today, RunTrigger.Scheduled, CancellationToken.None);
        await using AppDbContext dbContext = database.CreateContext();

        // Act
        // 또 시작하면 예외가 나야 합니다.
        RunStore runStore = CreateRunStore(dbContext, time);
        await Assert.That(async () => await runStore.StartAsync(Today, RunTrigger.Manual, CancellationToken.None))
            .Throws<RunAlreadyRunningException>();

        // Assert
        // run은 하나뿐이어야 합니다.
        await Assert.That(await dbContext.Runs.CountAsync()).IsEqualTo(1);
    }

    /// <summary>
    /// Running run을 집계와 함께 성공으로 끝내고, 호출자가 가진 run도 같은 값이 되는지 확인합니다.
    /// </summary>
    [Test]
    public async Task SucceedAsync_RunningRun_RecordsCountsAndRefreshesCallerRun()
    {
        // Arrange
        // run을 시작하고 시간을 흘려보냅니다.
        await database.MigrateAsync();
        await using AppDbContext dbContext = database.CreateContext();
        RunStore runStore = CreateRunStore(dbContext, time);
        Run run = await runStore.StartAsync(Today, RunTrigger.Scheduled, CancellationToken.None);
        time.Advance(TimeSpan.FromSeconds(30));
        var counts = new RunCounts(
            SourceCount: 10, VideoCount: 9, NewVideoCount: 2, VideoMetadataChangeCount: 3,
            ChannelCount: 4, NewChannelCount: 1, ChannelMetadataChangeCount: 5,
            UnavailableTransitionCount: 6, UntrackedTransitionCount: 7, QuotaUnits: 8);

        // Act
        // 성공으로 끝냅니다.
        await runStore.SucceedAsync(run, counts, CancellationToken.None);

        // Assert
        // 저장된 run과 호출자의 run 모두 성공 상태와 집계를 가져야 합니다.
        Run saved = await ReadRunAsync(run.Id);
        await Assert.That(saved.Status).IsEqualTo(RunStatus.Succeeded);
        await Assert.That(saved.FinishedAt).IsEqualTo(Now.UtcDateTime.AddSeconds(30));
        await Assert.That(saved.Error).IsNull();
        await Assert.That(saved.SourceCount).IsEqualTo(10);
        await Assert.That(saved.VideoCount).IsEqualTo(9);
        await Assert.That(saved.NewVideoCount).IsEqualTo(2);
        await Assert.That(saved.VideoMetadataChangeCount).IsEqualTo(3);
        await Assert.That(saved.ChannelCount).IsEqualTo(4);
        await Assert.That(saved.NewChannelCount).IsEqualTo(1);
        await Assert.That(saved.ChannelMetadataChangeCount).IsEqualTo(5);
        await Assert.That(saved.UnavailableTransitionCount).IsEqualTo(6);
        await Assert.That(saved.UntrackedTransitionCount).IsEqualTo(7);
        await Assert.That(saved.QuotaUnits).IsEqualTo(8);
        await Assert.That(run.Status).IsEqualTo(RunStatus.Succeeded);
        await Assert.That(run.FinishedAt).IsEqualTo(saved.FinishedAt);
        await Assert.That(run.VideoCount).IsEqualTo(9);
    }

    /// <summary>
    /// 다른 프로세스가 이미 실패로 정리한 run은 성공으로 끝낼 수 없고, 먼저 기록된 결과가 남는지 확인합니다.
    /// </summary>
    [Test]
    public async Task SucceedAsync_RunFailedByAnotherProcess_ThrowsAndKeepsFailed()
    {
        // Arrange
        // run을 시작한 뒤 다른 연결에서 정리합니다.
        await database.MigrateAsync();
        await using AppDbContext dbContext = database.CreateContext();
        RunStore runStore = CreateRunStore(dbContext, time);
        Run run = await runStore.StartAsync(Today, RunTrigger.Manual, CancellationToken.None);
        await FailInterruptedFromAnotherConnectionAsync();
        var counts = new RunCounts(1, 1, 1, 0, 1, 1, 0, 0, 0, 2);

        // Act
        // 성공으로 끝내려 하면 예외가 나야 합니다.
        await Assert.That(async () => await runStore.SucceedAsync(run, counts, CancellationToken.None))
            .Throws<RunAlreadyFinishedException>();

        // Assert
        // 실패 기록이 그대로 남고 집계는 쓰이지 않아야 합니다.
        Run saved = await ReadRunAsync(run.Id);
        await Assert.That(saved.Status).IsEqualTo(RunStatus.Failed);
        await Assert.That(saved.Error).IsEqualTo("프로세스 종료로 중단됨");
        await Assert.That(saved.VideoCount).IsEqualTo(0);
    }

    /// <summary>
    /// Running run을 사유와 수집 결과의 수와 함께 중단으로 끝내는지 확인합니다.
    /// </summary>
    [Test]
    public async Task AbortAsync_RunningRun_RecordsReasonAndFetchResultCounts()
    {
        // Arrange
        // run을 시작하고, 소스 3개 중 1개만 반환한 수집 결과를 준비합니다.
        await database.MigrateAsync();
        await using AppDbContext dbContext = database.CreateContext();
        RunStore runStore = CreateRunStore(dbContext, time);
        Run run = await runStore.StartAsync(Today, RunTrigger.Scheduled, CancellationToken.None);
        var fetchResult = new FetchResult(["v1", "v2", "v3"], [Video("v1")], [Channel("ch1")], QuotaUnits: 2);

        // Act
        // 중단으로 끝냅니다.
        await runStore.AbortAsync(run, fetchResult, "소스 이상", CancellationToken.None);

        // Assert
        // 사유와 판단 근거가 된 수가 남고, 호출자의 run도 중단 상태여야 합니다.
        Run saved = await ReadRunAsync(run.Id);
        await Assert.That(saved.Status).IsEqualTo(RunStatus.Aborted);
        await Assert.That(saved.FinishedAt).IsEqualTo(Now.UtcDateTime);
        await Assert.That(saved.Error).IsEqualTo("소스 이상");
        await Assert.That(saved.SourceCount).IsEqualTo(3);
        await Assert.That(saved.VideoCount).IsEqualTo(1);
        await Assert.That(saved.QuotaUnits).IsEqualTo(2);
        await Assert.That(run.Status).IsEqualTo(RunStatus.Aborted);
    }

    /// <summary>
    /// 다른 프로세스가 이미 실패로 정리한 run은 중단으로 끝낼 수 없는지 확인합니다.
    /// </summary>
    [Test]
    public async Task AbortAsync_RunFailedByAnotherProcess_ThrowsAndKeepsFailed()
    {
        // Arrange
        // run을 시작한 뒤 다른 연결에서 정리합니다.
        await database.MigrateAsync();
        await using AppDbContext dbContext = database.CreateContext();
        RunStore runStore = CreateRunStore(dbContext, time);
        Run run = await runStore.StartAsync(Today, RunTrigger.Manual, CancellationToken.None);
        await FailInterruptedFromAnotherConnectionAsync();
        var fetchResult = new FetchResult([], [], [], QuotaUnits: 0);

        // Act
        // 중단으로 끝내려 하면 예외가 나야 합니다.
        await Assert.That(async () => await runStore.AbortAsync(run, fetchResult, "소스 이상", CancellationToken.None))
            .Throws<RunAlreadyFinishedException>();

        // Assert
        // 실패 기록이 그대로 남아야 합니다.
        Run saved = await ReadRunAsync(run.Id);
        await Assert.That(saved.Status).IsEqualTo(RunStatus.Failed);
        await Assert.That(saved.Error).IsEqualTo("프로세스 종료로 중단됨");
    }

    /// <summary>
    /// Running run을 예외의 종류와 메시지를 사유로 남기며 실패로 끝내는지 확인합니다.
    /// </summary>
    [Test]
    public async Task FailAsync_RunningRun_RecordsFailedWithExceptionAsError()
    {
        // Arrange
        // run을 시작합니다.
        await database.MigrateAsync();
        await using AppDbContext dbContext = database.CreateContext();
        RunStore runStore = CreateRunStore(dbContext, time);
        Run run = await runStore.StartAsync(Today, RunTrigger.Scheduled, CancellationToken.None);

        // Act
        // 예외를 원인으로 실패로 끝냅니다.
        await runStore.FailAsync(run.Id, new InvalidOperationException("boom"));

        // Assert
        // 실패 상태와 예외의 종류·메시지가 남아야 합니다.
        Run saved = await ReadRunAsync(run.Id);
        await Assert.That(saved.Status).IsEqualTo(RunStatus.Failed);
        await Assert.That(saved.FinishedAt).IsEqualTo(Now.UtcDateTime);
        await Assert.That(saved.Error).IsEqualTo("InvalidOperationException: boom");
    }

    /// <summary>
    /// 취소로 끝난 수집은 사유를 "취소됨"으로 남기며 실패로 끝내는지 확인합니다.
    /// </summary>
    [Test]
    public async Task FailAsync_CancelledRun_RecordsFailedAsCancelled()
    {
        // Arrange
        // run을 시작합니다.
        await database.MigrateAsync();
        await using AppDbContext dbContext = database.CreateContext();
        RunStore runStore = CreateRunStore(dbContext, time);
        Run run = await runStore.StartAsync(Today, RunTrigger.Scheduled, CancellationToken.None);

        // Act
        // 취소를 원인으로 실패로 끝냅니다.
        await runStore.FailAsync(run.Id, new OperationCanceledException());

        // Assert
        // 실패 상태와 취소 사유가 남아야 합니다.
        Run saved = await ReadRunAsync(run.Id);
        await Assert.That(saved.Status).IsEqualTo(RunStatus.Failed);
        await Assert.That(saved.Error).IsEqualTo("취소됨");
    }

    /// <summary>
    /// 이미 끝난 run은 실패로 덮어쓰지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task FailAsync_RunAlreadySucceeded_KeepsSucceeded()
    {
        // Arrange
        // 성공으로 끝난 run을 준비합니다.
        await database.MigrateAsync();
        int runId = await SeedFinishedAsync(Today, RunStatus.Succeeded, Now.UtcDateTime);
        await using AppDbContext dbContext = database.CreateContext();

        // Act
        // 실패로 끝내려 합니다.
        await CreateRunStore(dbContext, time).FailAsync(runId, new InvalidOperationException("boom"));

        // Assert
        // 성공 기록이 그대로 남아야 합니다.
        Run saved = await ReadRunAsync(runId);
        await Assert.That(saved.Status).IsEqualTo(RunStatus.Succeeded);
        await Assert.That(saved.Error).IsNull();
    }

    /// <summary>
    /// 남은 Running run만 실패로 정리하고, 이미 끝난 run은 그대로 두는지 확인합니다.
    /// </summary>
    [Test]
    public async Task FailInterruptedAsync_LeftoverRunningRun_MarksOnlyItFailed()
    {
        // Arrange
        // 성공한 run과, 이전 프로세스가 남긴 Running run을 준비합니다.
        await database.MigrateAsync();
        int succeededId = await SeedFinishedAsync(Today.AddDays(-1), RunStatus.Succeeded, Now.UtcDateTime.AddDays(-1));
        await using (AppDbContext crashedContext = database.CreateContext())
        {
            await CreateRunStore(crashedContext, time).StartAsync(Today, RunTrigger.Scheduled, CancellationToken.None);
        }
        time.Advance(TimeSpan.FromMinutes(5));
        await using AppDbContext dbContext = database.CreateContext();

        // Act
        // 비정상 종료로 남은 run을 정리합니다.
        int interrupted = await CreateRunStore(dbContext, time).FailInterruptedAsync(CancellationToken.None);

        // Assert
        // Running이던 run만 실패가 되고, 그 뒤로는 새 run을 시작할 수 있어야 합니다.
        await Assert.That(interrupted).IsEqualTo(1);
        Run leftover = await dbContext.Runs.AsNoTracking().SingleAsync(r => r.Id != succeededId);
        await Assert.That(leftover.Status).IsEqualTo(RunStatus.Failed);
        await Assert.That(leftover.FinishedAt).IsEqualTo(Now.UtcDateTime.AddMinutes(5));
        await Assert.That(leftover.Error).IsEqualTo("프로세스 종료로 중단됨");
        await Assert.That((await ReadRunAsync(succeededId)).Status).IsEqualTo(RunStatus.Succeeded);
        Run next = await CreateRunStore(dbContext, time)
            .StartAsync(Today, RunTrigger.Scheduled, CancellationToken.None);
        await Assert.That(next.Status).IsEqualTo(RunStatus.Running);
    }

    /// <summary>
    /// 마지막 성공 run을 스냅숏 날짜가 가장 늦은 것, 같은 날짜면 나중에 시작한 것으로 고르는지 확인합니다.
    /// </summary>
    [Test]
    public async Task FindLastSucceededAsync_SeveralRuns_PicksLatestSnapshotDateThenLatestStart()
    {
        // Arrange
        // 어제 성공, 오늘 성공 둘, 오늘의 더 늦은 실패를 준비합니다.
        await database.MigrateAsync();
        DateTime start = Now.UtcDateTime;
        await SeedFinishedAsync(Today.AddDays(-1), RunStatus.Succeeded, start.AddDays(-1));
        await SeedFinishedAsync(Today, RunStatus.Succeeded, start);
        int expectedId = await SeedFinishedAsync(Today, RunStatus.Succeeded, start.AddHours(1));
        await SeedFinishedAsync(Today, RunStatus.Failed, start.AddHours(2));
        await using AppDbContext dbContext = database.CreateContext();

        // Act
        // 마지막 성공 run을 찾습니다.
        Run? found = await CreateRunStore(dbContext, time).FindLastSucceededAsync(CancellationToken.None);

        // Assert
        // 오늘 나중에 시작한 성공 run이어야 합니다.
        await Assert.That(found?.Id).IsEqualTo(expectedId);
    }

    /// <summary>
    /// 성공한 run이 없으면 마지막 성공 run으로 null을 돌려주는지 확인합니다.
    /// </summary>
    [Test]
    public async Task FindLastSucceededAsync_NoSucceededRun_ReturnsNull()
    {
        // Arrange
        // 실패한 run만 준비합니다.
        await database.MigrateAsync();
        await SeedFinishedAsync(Today, RunStatus.Failed, Now.UtcDateTime);
        await using AppDbContext dbContext = database.CreateContext();

        // Act
        // 마지막 성공 run을 찾습니다.
        Run? found = await CreateRunStore(dbContext, time).FindLastSucceededAsync(CancellationToken.None);

        // Assert
        // 없어야 합니다.
        await Assert.That(found).IsNull();
    }

    /// <summary>
    /// 날짜별 조회가 그 날짜의 run과 다른 날짜의 실행 중인 run만 돌려주는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ListOnDateOrRunningAsync_RunsOnSeveralDates_ReturnsGivenDateAndRunningRun()
    {
        // Arrange
        // 그제 성공, 어제 날짜로 시작해 아직 실행 중인 run, 오늘 실패 둘을 준비합니다.
        await database.MigrateAsync();
        DateTime start = Now.UtcDateTime;
        await SeedFinishedAsync(Today.AddDays(-2), RunStatus.Succeeded, start.AddDays(-2));
        await SeedFinishedAsync(Today, RunStatus.Failed, start);
        await SeedFinishedAsync(Today, RunStatus.Aborted, start.AddHours(1));
        await using AppDbContext dbContext = database.CreateContext();
        RunStore runStore = CreateRunStore(dbContext, time);
        Run running = await runStore.StartAsync(
            Today.AddDays(-1), RunTrigger.Scheduled, CancellationToken.None);

        // Act
        // 오늘 기준 run 목록을 읽습니다.
        IReadOnlyList<Run> runs = await runStore.ListOnDateOrRunningAsync(Today, CancellationToken.None);

        // Assert
        // 오늘 run 둘과 어제의 실행 중인 run만 있어야 합니다.
        await Assert.That(runs.Count).IsEqualTo(3);
        await Assert.That(runs.Count(r => r.SnapshotDate == Today)).IsEqualTo(2);
        await Assert.That(runs.Single(r => r.SnapshotDate != Today).Id).IsEqualTo(running.Id);
    }

    /// <summary>
    /// 테스트 프레임워크가 테스트를 마친 뒤 호출하며, 여기서는 임시 데이터베이스를 지웁니다.
    /// </summary>
    public void Dispose()
    {
        database.Dispose();
    }
}
