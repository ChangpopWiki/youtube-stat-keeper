using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Service.Workers;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

/// <summary>
/// <see cref="CollectionSchedule"/>의 대기·실행 판단을 검증하는 테스트입니다.
/// </summary>
public class CollectionScheduleTests
{
    // 기본 예정 시각(00:00 KST)에서 2026-01-10 KST의 예정 시각은 2026-01-09 15:00 UTC입니다.
    private static readonly DateTime Scheduled = new(2026, 1, 9, 15, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime NextScheduled = Scheduled.AddDays(1);

    // 기본 수집 설정
    private static readonly CollectionOptions Defaults = new();

    /// <summary>
    /// 2026년 1월의 UTC 시각을 만듭니다.
    /// </summary>
    /// <param name="day">일.</param>
    /// <param name="hour">시.</param>
    /// <param name="minute">분.</param>
    /// <param name="second">초.</param>
    /// <returns>UTC 시각.</returns>
    private static DateTime Utc(int day, int hour, int minute = 0, int second = 0) =>
        new(2026, 1, day, hour, minute, second, DateTimeKind.Utc);

    /// <summary>
    /// 오늘 스냅숏 날짜의 run을 만듭니다.
    /// </summary>
    /// <param name="status">run 상태.</param>
    /// <param name="trigger">run을 시작한 계기.</param>
    /// <param name="finishedAt">끝난 UTC 시각. 실행 중이면 null.</param>
    /// <returns>run.</returns>
    private static CollectionRun Run(
        CollectionRunStatus status,
        CollectionRunTrigger trigger = CollectionRunTrigger.Scheduled,
        DateTime? finishedAt = null) => new()
        {
            SnapshotDate = KstDate.DateOf(Scheduled),
            Status = status,
            Trigger = trigger,
            StartedAt = Scheduled,
            FinishedAt = finishedAt,
        };

    /// <summary>
    /// 예정 시각 전이면 예정 시각까지 기다리는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_BeforeScheduledTime_WaitsUntilScheduledTime()
    {
        // Arrange
        // 06:00 KST(= 전날 21:00 UTC) 설정을 준비합니다. 자정 설정에서는 "예정 시각 전"이 생기지 않습니다.
        var options = new CollectionOptions { TimeKst = new TimeOnly(6, 0) };

        // Act
        // 예정 시각 1초 전에 판단합니다.
        ScheduleDecision decision = CollectionSchedule.Decide(Utc(9, 20, 59, 59), options, []);

        // Assert
        // 예정 시각까지 기다려야 합니다.
        await Assert.That(decision.IsDueNow).IsFalse();
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(Utc(9, 21));
    }

    /// <summary>
    /// 예정 시각 정각이면 바로 실행하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_ExactlyAtScheduledTime_RunsNow()
    {
        // Act
        // 예정 시각에 판단합니다.
        ScheduleDecision decision = CollectionSchedule.Decide(Scheduled, Defaults, []);

        // Assert
        // 지금 실행해야 합니다.
        await Assert.That(decision.IsDueNow).IsTrue();
        await Assert.That(decision.WaitUntilUtc).IsNull();
    }

    /// <summary>
    /// 예정 시각 전이라는 판단이 run 기록보다 먼저인지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_BeforeScheduledTime_TakesPrecedenceOverRuns()
    {
        // Arrange
        // 06:00 KST 설정과 이미 성공한 run을 준비합니다.
        var options = new CollectionOptions { TimeKst = new TimeOnly(6, 0) };
        CollectionRun[] runs = [Run(CollectionRunStatus.Succeeded, finishedAt: Utc(9, 20))];

        // Act
        // 예정 시각 전에 판단합니다.
        ScheduleDecision decision = CollectionSchedule.Decide(Utc(9, 20, 59), options, runs);

        // Assert
        // 내일이 아니라 오늘 예정 시각까지 기다려야 합니다.
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(Utc(9, 21));
    }

    /// <summary>
    /// 자정이 아닌 예정 시각의 경계를 지키는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_NonMidnightTime_WaitsUntilScheduledBoundary()
    {
        // Arrange
        // 09:30 KST(= 00:30 UTC) 설정을 준비합니다.
        var options = new CollectionOptions { TimeKst = new TimeOnly(9, 30) };

        // Act
        // 예정 시각 1초 전과 정각에 판단합니다.
        ScheduleDecision before = CollectionSchedule.Decide(Utc(10, 0, 29, 59), options, []);
        ScheduleDecision atScheduled = CollectionSchedule.Decide(Utc(10, 0, 30), options, []);

        // Assert
        // 1초 전에는 기다리고, 정각에는 실행해야 합니다.
        await Assert.That(before.WaitUntilUtc).IsEqualTo(Utc(10, 0, 30));
        await Assert.That(atScheduled.IsDueNow).IsTrue();
    }

    /// <summary>
    /// 자정이 아닌 예정 시각에서 성공한 뒤에는 내일 예정 시각까지 기다리는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_NonMidnightTimeAfterSuccess_WaitsUntilTomorrowsScheduledTime()
    {
        // Arrange
        // 09:30 KST 설정과 오늘 성공한 run을 준비합니다.
        var options = new CollectionOptions { TimeKst = new TimeOnly(9, 30) };
        CollectionRun[] runs = [Run(CollectionRunStatus.Succeeded, finishedAt: Utc(10, 1))];

        // Act
        // 성공 뒤에 판단합니다.
        ScheduleDecision decision = CollectionSchedule.Decide(Utc(10, 2), options, runs);

        // Assert
        // 내일 09:30 KST(= 00:30 UTC)까지 기다려야 합니다.
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(Utc(11, 0, 30));
    }

    /// <summary>
    /// 오늘 성공했으면 내일 예정 시각까지 기다리는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_SucceededToday_WaitsUntilTomorrowsScheduledTime()
    {
        // Arrange
        // 오늘 성공한 run을 준비합니다.
        CollectionRun[] runs = [Run(CollectionRunStatus.Succeeded, finishedAt: Utc(9, 16))];

        // Act
        // 성공 뒤에 판단합니다.
        ScheduleDecision decision = CollectionSchedule.Decide(Utc(9, 20), Defaults, runs);

        // Assert
        // 내일 예정 시각까지 기다려야 합니다.
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(NextScheduled);
    }

    /// <summary>
    /// 성공한 run과 실행 중인 run이 함께 있으면 성공을 우선하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_SucceededAndRunning_SucceededWins()
    {
        // Arrange
        // 실행 중인 run과 성공한 run을 준비합니다.
        CollectionRun[] runs =
        [
            Run(CollectionRunStatus.Running),
            Run(CollectionRunStatus.Succeeded, finishedAt: Utc(9, 16)),
        ];

        // Act
        // 판단합니다.
        ScheduleDecision decision = CollectionSchedule.Decide(Utc(9, 20), Defaults, runs);

        // Assert
        // 내일 예정 시각까지 기다려야 합니다.
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(NextScheduled);
    }

    /// <summary>
    /// 다른 run이 실행 중이면 잠시 뒤 다시 확인하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_RunningToday_RechecksAfterRunningRecheckDelay()
    {
        // Arrange
        // 실행 중인 run을 준비합니다.
        DateTime now = Utc(9, 20);
        CollectionRun[] runs = [Run(CollectionRunStatus.Running)];

        // Act
        // 판단합니다.
        ScheduleDecision decision = CollectionSchedule.Decide(now, Defaults, runs);

        // Assert
        // 재확인 간격 뒤까지 기다려야 합니다.
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(now + CollectionSchedule.RunningRecheckDelay);
    }

    /// <summary>
    /// 실행 중이라는 판단이 횟수 소진과 재시도 간격보다 먼저인지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_RunningToday_TakesPrecedenceOverMaxRunsAndRetryInterval()
    {
        // Arrange
        // 방금 끝난 실패 4회와 실행 중인 run을 준비합니다.
        DateTime now = Utc(9, 20);
        List<CollectionRun> runs = Enumerable.Range(0, 4)
            .Select(_ => Run(CollectionRunStatus.Failed, finishedAt: now))
            .Append(Run(CollectionRunStatus.Running))
            .ToList();

        // Act
        // 판단합니다.
        ScheduleDecision decision = CollectionSchedule.Decide(now, Defaults, runs);

        // Assert
        // 재확인 간격 뒤까지 기다려야 합니다.
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(now + CollectionSchedule.RunningRecheckDelay);
    }

    /// <summary>
    /// 자동 실행 횟수를 다 썼으면 내일까지 기다리는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_MaxScheduledRunsReached_WaitsUntilTomorrow()
    {
        // Arrange
        // 하루 2회 설정과 자동 실행 실패 2회를 준비합니다.
        var options = new CollectionOptions { MaxRunsPerDay = 2, RetryInterval = TimeSpan.FromMinutes(1) };
        CollectionRun[] runs =
        [
            Run(CollectionRunStatus.Failed, finishedAt: Utc(9, 16)),
            Run(CollectionRunStatus.Failed, finishedAt: Utc(9, 17)),
        ];

        // Act
        // 재시도 간격이 지난 뒤 판단합니다.
        ScheduleDecision decision = CollectionSchedule.Decide(Utc(9, 23), options, runs);

        // Assert
        // 내일 예정 시각까지 기다려야 합니다.
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(NextScheduled);
    }

    /// <summary>
    /// 수동 실행 실패는 자동 실행 횟수에 넣지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_ManualFailures_DoNotConsumeMaxRuns()
    {
        // Arrange
        // 하루 2회 설정과 수동 실패 3회, 자동 실패 1회를 준비합니다.
        var options = new CollectionOptions { MaxRunsPerDay = 2, RetryInterval = TimeSpan.FromMinutes(1) };
        CollectionRun[] runs =
        [
            Run(CollectionRunStatus.Failed, CollectionRunTrigger.Manual, Utc(9, 16)),
            Run(CollectionRunStatus.Failed, CollectionRunTrigger.Manual, Utc(9, 17)),
            Run(CollectionRunStatus.Failed, CollectionRunTrigger.Manual, Utc(9, 18)),
            Run(CollectionRunStatus.Failed, CollectionRunTrigger.Scheduled, Utc(9, 19)),
        ];

        // Act
        // 재시도 간격이 지난 뒤 판단합니다.
        ScheduleDecision decision = CollectionSchedule.Decide(Utc(9, 23), options, runs);

        // Assert
        // 지금 실행해야 합니다.
        await Assert.That(decision.IsDueNow).IsTrue();
    }

    /// <summary>
    /// 재시도 간격 안이면 재시도 시각까지 기다리는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_WithinRetryInterval_WaitsUntilRetryTime()
    {
        // Arrange
        // 방금 실패한 run을 준비합니다.
        DateTime finished = Utc(9, 16);
        CollectionRun[] runs = [Run(CollectionRunStatus.Failed, finishedAt: finished)];

        // Act
        // 30분 뒤에 판단합니다.
        ScheduleDecision decision = CollectionSchedule.Decide(Utc(9, 16, 30), Defaults, runs);

        // Assert
        // 재시도 시각까지 기다려야 합니다.
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(finished + Defaults.RetryInterval);
    }

    /// <summary>
    /// 재시도 시각 정각이면 바로 실행하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_ExactlyAtRetryTime_RunsNow()
    {
        // Arrange
        // 실패한 run을 준비합니다.
        DateTime finished = Utc(9, 16);
        CollectionRun[] runs = [Run(CollectionRunStatus.Failed, finishedAt: finished)];

        // Act
        // 재시도 시각에 판단합니다.
        ScheduleDecision decision = CollectionSchedule.Decide(finished + Defaults.RetryInterval, Defaults, runs);

        // Assert
        // 지금 실행해야 합니다.
        await Assert.That(decision.IsDueNow).IsTrue();
    }

    /// <summary>
    /// 수동 실행 실패도 다음 재시도 시각을 늦추는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_ManualFailedRunFinishedAt_DelaysRetry()
    {
        // Arrange
        // 방금 실패한 수동 run을 준비합니다.
        DateTime finished = Utc(9, 16);
        CollectionRun[] runs = [Run(CollectionRunStatus.Failed, CollectionRunTrigger.Manual, finished)];

        // Act
        // 10분 뒤에 판단합니다.
        ScheduleDecision decision = CollectionSchedule.Decide(Utc(9, 16, 10), Defaults, runs);

        // Assert
        // 재시도 시각까지 기다려야 합니다.
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(finished + Defaults.RetryInterval);
    }

    /// <summary>
    /// 여러 run 가운데 가장 늦게 끝난 시각을 기준으로 삼는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_SeveralFinishedRuns_UsesLatestFinishedAt()
    {
        // Arrange
        // 끝난 시각이 다른 실패 run 두 개를 준비합니다.
        CollectionRun[] runs =
        [
            Run(CollectionRunStatus.Failed, finishedAt: Utc(9, 16)),
            Run(CollectionRunStatus.Failed, finishedAt: Utc(9, 18)),
        ];

        // Act
        // 판단합니다.
        ScheduleDecision decision = CollectionSchedule.Decide(Utc(9, 18, 10), Defaults, runs);

        // Assert
        // 늦게 끝난 run 기준 재시도 시각까지 기다려야 합니다.
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(Utc(9, 19));
    }

    /// <summary>
    /// 재시도 시각이 내일 예정 시각을 넘으면 내일 예정 시각으로 줄이는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_RetryTimePastTomorrowsScheduledTime_IsCappedAtTomorrow()
    {
        // Arrange
        // 14:30 UTC에 끝난 실패 run을 준비합니다. 재시도 시각 15:30이 내일 예정 시각(15:00)을 넘습니다.
        CollectionRun[] runs = [Run(CollectionRunStatus.Failed, finishedAt: Utc(10, 14, 30))];

        // Act
        // 판단합니다.
        ScheduleDecision decision = CollectionSchedule.Decide(Utc(10, 14, 45), Defaults, runs);

        // Assert
        // 내일 예정 시각까지 기다려야 합니다.
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(NextScheduled);
    }

    /// <summary>
    /// 오늘 run이 하나도 없으면 바로 실행하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_NoRunsToday_RunsNow()
    {
        // Act
        // run 없이 판단합니다.
        ScheduleDecision decision = CollectionSchedule.Decide(Utc(9, 20), Defaults, []);

        // Assert
        // 지금 실행해야 합니다.
        await Assert.That(decision.IsDueNow).IsTrue();
    }
    /// <summary>
    /// 다른 날짜의 run이 실행 중이어도 새 run을 시작하지 않고 잠시 뒤 다시 확인하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_RunningOnAnotherDate_RechecksAfterRunningRecheckDelay()
    {
        // Arrange
        // 어제 날짜로 시작해 아직 실행 중인 run을 준비합니다.
        DateTime now = Utc(9, 20);
        CollectionRun running = Run(CollectionRunStatus.Running);
        running.SnapshotDate = running.SnapshotDate.AddDays(-1);

        // Act
        // 판단합니다.
        ScheduleDecision decision = CollectionSchedule.Decide(now, Defaults, [running]);

        // Assert
        // 재확인 간격 뒤까지 기다려야 합니다.
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(now + CollectionSchedule.RunningRecheckDelay);
    }

    /// <summary>
    /// 다른 날짜의 끝난 run은 오늘의 성공·횟수·재시도 간격 판단에 넣지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_FinishedRunsOnAnotherDate_AreIgnored()
    {
        // Arrange
        // 어제 날짜의 성공 run과 방금 끝난 실패 4회를 준비합니다.
        DateTime now = Utc(9, 20);
        List<CollectionRun> runs = Enumerable.Range(0, 4)
            .Select(_ => Run(CollectionRunStatus.Failed, finishedAt: now))
            .Append(Run(CollectionRunStatus.Succeeded, finishedAt: now))
            .ToList();
        foreach (CollectionRun run in runs)
            run.SnapshotDate = run.SnapshotDate.AddDays(-1);

        // Act
        // 판단합니다.
        ScheduleDecision decision = CollectionSchedule.Decide(now, Defaults, runs);

        // Assert
        // 오늘 run이 없는 것과 같으므로 지금 실행해야 합니다.
        await Assert.That(decision.IsDueNow).IsTrue();
    }

    /// <summary>
    /// 자동 실행 횟수가 남아 있으면 오늘 수집이 성공할 기회가 남았다고 보는지 확인합니다. 수동 실행은 횟수에 넣지 않습니다.
    /// </summary>
    [Test]
    public async Task HasAttemptLeft_ScheduledRunsBelowMax_ReturnsTrue()
    {
        // Arrange
        // 자동 실패 3회와 수동 실패 2회를 준비합니다.
        DateOnly today = KstDate.DateOf(Scheduled);
        List<CollectionRun> runs = Enumerable.Range(0, 3)
            .Select(_ => Run(CollectionRunStatus.Failed, finishedAt: Utc(9, 18)))
            .Concat(Enumerable.Range(0, 2).Select(_ => Run(CollectionRunStatus.Failed, CollectionRunTrigger.Manual, Utc(9, 18))))
            .ToList();

        // Act
        // 기회가 남았는지 확인합니다.
        bool hasAttemptLeft = CollectionSchedule.HasAttemptLeft(Utc(9, 20), Defaults, today, runs);

        // Assert
        // 자동 실행이 한 번 남았으므로 true여야 합니다.
        await Assert.That(hasAttemptLeft).IsTrue();
    }

    /// <summary>
    /// 자동 실행 횟수를 다 썼으면 기회가 없다고 보고, 그중 하나가 실행 중이면 남았다고 보는지 확인합니다.
    /// </summary>
    [Test]
    public async Task HasAttemptLeft_MaxScheduledRunsReached_DependsOnRunningRun()
    {
        // Arrange
        // 자동 실패 4회와, 마지막이 아직 실행 중인 경우를 준비합니다.
        DateOnly today = KstDate.DateOf(Scheduled);
        List<CollectionRun> allFailed = Enumerable.Range(0, 4)
            .Select(_ => Run(CollectionRunStatus.Failed, finishedAt: Utc(9, 18)))
            .ToList();
        List<CollectionRun> lastRunning = allFailed.Take(3).Append(Run(CollectionRunStatus.Running)).ToList();

        // Act
        // 두 경우에 기회가 남았는지 확인합니다.
        bool afterAllFailed = CollectionSchedule.HasAttemptLeft(Utc(9, 20), Defaults, today, allFailed);
        bool whileLastRunning = CollectionSchedule.HasAttemptLeft(Utc(9, 20), Defaults, today, lastRunning);

        // Assert
        // 모두 실패했으면 false, 마지막이 실행 중이면 true여야 합니다.
        await Assert.That(afterAllFailed).IsFalse();
        await Assert.That(whileLastRunning).IsTrue();
    }

    /// <summary>
    /// 날짜가 지난 수집은 그 날짜의 run이 실행 중일 때만 기회가 남았다고 보는지 확인합니다.
    /// </summary>
    [Test]
    public async Task HasAttemptLeft_PastDate_OnlyWhileItsRunIsRunning()
    {
        // Arrange
        // 어제 날짜의 실패 run과, 어제 날짜로 시작해 아직 실행 중인 run을 준비합니다.
        DateOnly yesterday = KstDate.DateOf(Scheduled).AddDays(-1);
        CollectionRun failed = Run(CollectionRunStatus.Failed, finishedAt: Utc(9, 14));
        failed.SnapshotDate = yesterday;
        CollectionRun running = Run(CollectionRunStatus.Running);
        running.SnapshotDate = yesterday;

        // Act
        // 자정이 지난 뒤 어제 날짜에 기회가 남았는지 확인합니다.
        bool afterFailure = CollectionSchedule.HasAttemptLeft(Utc(9, 20), Defaults, yesterday, [failed]);
        bool whileRunning = CollectionSchedule.HasAttemptLeft(Utc(9, 20), Defaults, yesterday, [failed, running]);

        // Assert
        // 횟수가 남았어도 날짜가 지났으면 false, 실행 중이면 true여야 합니다.
        await Assert.That(afterFailure).IsFalse();
        await Assert.That(whileRunning).IsTrue();
    }
}
