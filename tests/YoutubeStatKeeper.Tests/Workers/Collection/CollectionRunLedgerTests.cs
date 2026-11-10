using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Service.Workers.Collection;
using static YoutubeStatKeeper.Tests.Workers.Collection.CollectionFixtures;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

/// <summary>
/// <see cref="CollectionRunLedger"/>가 run을 조회하고, Running에서만 종료 전이를 기록하는지 검증하는 테스트입니다.
/// </summary>
public class CollectionRunLedgerTests : IDisposable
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
    private async Task<int> SeedFinishedAsync(DateOnly snapshotDate, CollectionRunStatus status, DateTime startedAt)
    {
        await using AppDbContext dbContext = database.CreateContext();
        var run = new CollectionRun
        {
            SnapshotDate = snapshotDate,
            Trigger = CollectionRunTrigger.Scheduled,
            Status = status,
            StartedAt = startedAt,
            FinishedAt = startedAt.AddMinutes(1)
        };
        dbContext.CollectionRuns.Add(run);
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
        await CreateLedger(otherContext, time).FailInterruptedAsync(CancellationToken.None);
    }

    /// <summary>
    /// DB에 저장된 run을 새 연결로 읽습니다.
    /// </summary>
    /// <param name="runId">읽을 run의 ID.</param>
    /// <returns>저장된 run.</returns>
    private async Task<CollectionRun> ReadRunAsync(int runId)
    {
        await using AppDbContext dbContext = database.CreateContext();
        return await dbContext.CollectionRuns.AsNoTracking().SingleAsync(r => r.Id == runId);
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
        CollectionRun run = await CreateLedger(dbContext, time)
            .StartAsync(Today, CollectionRunTrigger.Manual, CancellationToken.None);

        // Assert
        // Running run이 저장돼야 합니다.
        CollectionRun saved = await ReadRunAsync(run.Id);
        await Assert.That(saved.Status).IsEqualTo(CollectionRunStatus.Running);
        await Assert.That(saved.SnapshotDate).IsEqualTo(Today);
        await Assert.That(saved.Trigger).IsEqualTo(CollectionRunTrigger.Manual);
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
        await CreateLedger(firstContext, time).StartAsync(Today, CollectionRunTrigger.Scheduled, CancellationToken.None);
        await using AppDbContext dbContext = database.CreateContext();

        // Act
        // 또 시작하면 예외가 나야 합니다.
        CollectionRunLedger ledger = CreateLedger(dbContext, time);
        await Assert.That(async () => await ledger.StartAsync(Today, CollectionRunTrigger.Manual, CancellationToken.None))
            .Throws<CollectionAlreadyRunningException>();

        // Assert
        // run은 하나뿐이어야 합니다.
        await Assert.That(await dbContext.CollectionRuns.CountAsync()).IsEqualTo(1);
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
        CollectionRunLedger ledger = CreateLedger(dbContext, time);
        CollectionRun run = await ledger.StartAsync(Today, CollectionRunTrigger.Scheduled, CancellationToken.None);
        time.Advance(TimeSpan.FromSeconds(30));
        var counts = new CollectionRunCounts(
            SourceCount: 10, VideoCount: 9, NewVideoCount: 2, VideoMetadataChangeCount: 3,
            ChannelCount: 4, NewChannelCount: 1, ChannelMetadataChangeCount: 5,
            UnavailableTransitionCount: 6, UntrackedTransitionCount: 7, QuotaUnits: 8);

        // Act
        // 성공으로 끝냅니다.
        await ledger.SucceedAsync(run, counts, CancellationToken.None);

        // Assert
        // 저장된 run과 호출자의 run 모두 성공 상태와 집계를 가져야 합니다.
        CollectionRun saved = await ReadRunAsync(run.Id);
        await Assert.That(saved.Status).IsEqualTo(CollectionRunStatus.Succeeded);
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
        await Assert.That(run.Status).IsEqualTo(CollectionRunStatus.Succeeded);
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
        CollectionRunLedger ledger = CreateLedger(dbContext, time);
        CollectionRun run = await ledger.StartAsync(Today, CollectionRunTrigger.Manual, CancellationToken.None);
        await FailInterruptedFromAnotherConnectionAsync();
        var counts = new CollectionRunCounts(1, 1, 1, 0, 1, 1, 0, 0, 0, 2);

        // Act
        // 성공으로 끝내려 하면 예외가 나야 합니다.
        await Assert.That(async () => await ledger.SucceedAsync(run, counts, CancellationToken.None))
            .Throws<CollectionRunSupersededException>();

        // Assert
        // 실패 기록이 그대로 남고 집계는 쓰이지 않아야 합니다.
        CollectionRun saved = await ReadRunAsync(run.Id);
        await Assert.That(saved.Status).IsEqualTo(CollectionRunStatus.Failed);
        await Assert.That(saved.Error).IsEqualTo("프로세스 종료로 중단됨");
        await Assert.That(saved.VideoCount).IsEqualTo(0);
    }

    /// <summary>
    /// Running run을 사유와 스냅숏의 수와 함께 중단으로 끝내는지 확인합니다.
    /// </summary>
    [Test]
    public async Task AbortAsync_RunningRun_RecordsReasonAndSnapshotCounts()
    {
        // Arrange
        // run을 시작하고, 소스 3개 중 1개만 반환한 스냅숏을 준비합니다.
        await database.MigrateAsync();
        await using AppDbContext dbContext = database.CreateContext();
        CollectionRunLedger ledger = CreateLedger(dbContext, time);
        CollectionRun run = await ledger.StartAsync(Today, CollectionRunTrigger.Scheduled, CancellationToken.None);
        var snapshot = new CollectionSnapshot(["v1", "v2", "v3"], [Video("v1")], [Channel("ch1")], QuotaUnits: 2);

        // Act
        // 중단으로 끝냅니다.
        await ledger.AbortAsync(run, snapshot, "소스 이상", CancellationToken.None);

        // Assert
        // 사유와 판단 근거가 된 수가 남고, 호출자의 run도 중단 상태여야 합니다.
        CollectionRun saved = await ReadRunAsync(run.Id);
        await Assert.That(saved.Status).IsEqualTo(CollectionRunStatus.Aborted);
        await Assert.That(saved.FinishedAt).IsEqualTo(Now.UtcDateTime);
        await Assert.That(saved.Error).IsEqualTo("소스 이상");
        await Assert.That(saved.SourceCount).IsEqualTo(3);
        await Assert.That(saved.VideoCount).IsEqualTo(1);
        await Assert.That(saved.QuotaUnits).IsEqualTo(2);
        await Assert.That(run.Status).IsEqualTo(CollectionRunStatus.Aborted);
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
        CollectionRunLedger ledger = CreateLedger(dbContext, time);
        CollectionRun run = await ledger.StartAsync(Today, CollectionRunTrigger.Manual, CancellationToken.None);
        await FailInterruptedFromAnotherConnectionAsync();
        var snapshot = new CollectionSnapshot([], [], [], QuotaUnits: 0);

        // Act
        // 중단으로 끝내려 하면 예외가 나야 합니다.
        await Assert.That(async () => await ledger.AbortAsync(run, snapshot, "소스 이상", CancellationToken.None))
            .Throws<CollectionRunSupersededException>();

        // Assert
        // 실패 기록이 그대로 남아야 합니다.
        CollectionRun saved = await ReadRunAsync(run.Id);
        await Assert.That(saved.Status).IsEqualTo(CollectionRunStatus.Failed);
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
        CollectionRunLedger ledger = CreateLedger(dbContext, time);
        CollectionRun run = await ledger.StartAsync(Today, CollectionRunTrigger.Scheduled, CancellationToken.None);

        // Act
        // 예외를 원인으로 실패로 끝냅니다.
        await ledger.FailAsync(run.Id, new InvalidOperationException("boom"));

        // Assert
        // 실패 상태와 예외의 종류·메시지가 남아야 합니다.
        CollectionRun saved = await ReadRunAsync(run.Id);
        await Assert.That(saved.Status).IsEqualTo(CollectionRunStatus.Failed);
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
        CollectionRunLedger ledger = CreateLedger(dbContext, time);
        CollectionRun run = await ledger.StartAsync(Today, CollectionRunTrigger.Scheduled, CancellationToken.None);

        // Act
        // 취소를 원인으로 실패로 끝냅니다.
        await ledger.FailAsync(run.Id, new OperationCanceledException());

        // Assert
        // 실패 상태와 취소 사유가 남아야 합니다.
        CollectionRun saved = await ReadRunAsync(run.Id);
        await Assert.That(saved.Status).IsEqualTo(CollectionRunStatus.Failed);
        await Assert.That(saved.Error).IsEqualTo("취소됨");
    }

    /// <summary>
    /// 실패한 수집이 추적 중이던 변경분을 버려, 뒤따르는 저장에 섞이지 않게 하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task FailAsync_PendingChanges_AreDiscarded()
    {
        // Arrange
        // run을 시작하고, 저장하지 않은 채널을 추적 중으로 둡니다.
        await database.MigrateAsync();
        await using AppDbContext dbContext = database.CreateContext();
        CollectionRunLedger ledger = CreateLedger(dbContext, time);
        CollectionRun run = await ledger.StartAsync(Today, CollectionRunTrigger.Scheduled, CancellationToken.None);
        dbContext.Channels.Add(new Channel
        {
            ChannelId = "ch1",
            Metadata = new ChannelMetadata("Chan", null, null, null),
            Status = CollectionStatus.Available,
            UpdatedAt = Now.UtcDateTime
        });

        // Act
        // 실패로 끝낸 뒤 저장합니다.
        await ledger.FailAsync(run.Id, new InvalidOperationException("boom"));
        await dbContext.SaveChangesAsync();

        // Assert
        // 채널이 저장되지 않아야 합니다.
        await using AppDbContext verifyContext = database.CreateContext();
        await Assert.That(await verifyContext.Channels.CountAsync()).IsEqualTo(0);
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
        int runId = await SeedFinishedAsync(Today, CollectionRunStatus.Succeeded, Now.UtcDateTime);
        await using AppDbContext dbContext = database.CreateContext();

        // Act
        // 실패로 끝내려 합니다.
        await CreateLedger(dbContext, time).FailAsync(runId, new InvalidOperationException("boom"));

        // Assert
        // 성공 기록이 그대로 남아야 합니다.
        CollectionRun saved = await ReadRunAsync(runId);
        await Assert.That(saved.Status).IsEqualTo(CollectionRunStatus.Succeeded);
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
        int succeededId = await SeedFinishedAsync(Today.AddDays(-1), CollectionRunStatus.Succeeded, Now.UtcDateTime.AddDays(-1));
        await using (AppDbContext crashedContext = database.CreateContext())
        {
            await CreateLedger(crashedContext, time).StartAsync(Today, CollectionRunTrigger.Scheduled, CancellationToken.None);
        }
        time.Advance(TimeSpan.FromMinutes(5));
        await using AppDbContext dbContext = database.CreateContext();

        // Act
        // 중단된 run을 정리합니다.
        int interrupted = await CreateLedger(dbContext, time).FailInterruptedAsync(CancellationToken.None);

        // Assert
        // Running이던 run만 실패가 되고, 그 뒤로는 새 run을 시작할 수 있어야 합니다.
        await Assert.That(interrupted).IsEqualTo(1);
        CollectionRun leftover = await dbContext.CollectionRuns.AsNoTracking().SingleAsync(r => r.Id != succeededId);
        await Assert.That(leftover.Status).IsEqualTo(CollectionRunStatus.Failed);
        await Assert.That(leftover.FinishedAt).IsEqualTo(Now.UtcDateTime.AddMinutes(5));
        await Assert.That(leftover.Error).IsEqualTo("프로세스 종료로 중단됨");
        await Assert.That((await ReadRunAsync(succeededId)).Status).IsEqualTo(CollectionRunStatus.Succeeded);
        CollectionRun next = await CreateLedger(dbContext, time)
            .StartAsync(Today, CollectionRunTrigger.Scheduled, CancellationToken.None);
        await Assert.That(next.Status).IsEqualTo(CollectionRunStatus.Running);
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
        await SeedFinishedAsync(Today.AddDays(-1), CollectionRunStatus.Succeeded, start.AddDays(-1));
        await SeedFinishedAsync(Today, CollectionRunStatus.Succeeded, start);
        int expectedId = await SeedFinishedAsync(Today, CollectionRunStatus.Succeeded, start.AddHours(1));
        await SeedFinishedAsync(Today, CollectionRunStatus.Failed, start.AddHours(2));
        await using AppDbContext dbContext = database.CreateContext();

        // Act
        // 마지막 성공 run을 찾습니다.
        CollectionRun? found = await CreateLedger(dbContext, time).FindLastSucceededAsync(CancellationToken.None);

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
        await SeedFinishedAsync(Today, CollectionRunStatus.Failed, Now.UtcDateTime);
        await using AppDbContext dbContext = database.CreateContext();

        // Act
        // 마지막 성공 run을 찾습니다.
        CollectionRun? found = await CreateLedger(dbContext, time).FindLastSucceededAsync(CancellationToken.None);

        // Assert
        // 없어야 합니다.
        await Assert.That(found).IsNull();
    }

    /// <summary>
    /// 날짜별 조회가 그 날짜의 run과 다른 날짜의 실행 중인 run만 돌려주고, 성공 여부는 그 날짜의 성공 run으로만 판단하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ListOnOrRunningAsyncAndHasSucceededOnAsync_RunsOnSeveralDates_SeeGivenDateAndRunningRun()
    {
        // Arrange
        // 그제 성공, 어제 날짜로 시작해 아직 실행 중인 run, 오늘 실패 둘을 준비합니다.
        await database.MigrateAsync();
        DateTime start = Now.UtcDateTime;
        await SeedFinishedAsync(Today.AddDays(-2), CollectionRunStatus.Succeeded, start.AddDays(-2));
        await SeedFinishedAsync(Today, CollectionRunStatus.Failed, start);
        await SeedFinishedAsync(Today, CollectionRunStatus.Aborted, start.AddHours(1));
        await using AppDbContext dbContext = database.CreateContext();
        CollectionRunLedger ledger = CreateLedger(dbContext, time);
        CollectionRun running = await ledger.StartAsync(
            Today.AddDays(-1), CollectionRunTrigger.Scheduled, CancellationToken.None);

        // Act
        // 오늘 기준 run 목록과 날짜별 성공 여부를 읽습니다.
        IReadOnlyList<CollectionRun> runs = await ledger.ListOnOrRunningAsync(Today, CancellationToken.None);
        bool hasSucceededToday = await ledger.HasSucceededOnAsync(Today, CancellationToken.None);
        bool hasSucceededTwoDaysAgo = await ledger.HasSucceededOnAsync(Today.AddDays(-2), CancellationToken.None);

        // Assert
        // 오늘 run 둘과 어제의 실행 중인 run만 있고, 성공은 그제에만 있어야 합니다.
        await Assert.That(runs.Count).IsEqualTo(3);
        await Assert.That(runs.Count(r => r.SnapshotDate == Today)).IsEqualTo(2);
        await Assert.That(runs.Single(r => r.SnapshotDate != Today).Id).IsEqualTo(running.Id);
        await Assert.That(hasSucceededToday).IsFalse();
        await Assert.That(hasSucceededTwoDaysAgo).IsTrue();
    }

    /// <summary>
    /// 테스트 프레임워크가 테스트를 마친 뒤 호출하며, 여기서는 임시 데이터베이스를 지웁니다.
    /// </summary>
    public void Dispose()
    {
        database.Dispose();
    }
}
