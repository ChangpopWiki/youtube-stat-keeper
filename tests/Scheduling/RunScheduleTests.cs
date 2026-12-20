using YoutubeStatKeeper.Service;
using YoutubeStatKeeper.Service.Models;
using YoutubeStatKeeper.Service.Scheduling;

namespace YoutubeStatKeeper.Tests.Scheduling;

/// <summary>
/// <see cref="RunSchedule"/>의 예정 시각 계산과 대기·실행 판단을 검증하는 테스트입니다.
/// </summary>
public class RunScheduleTests
{
    // 기본 설정(00:00 KST, 하루 간격)에서 2026-01-10 KST의 예정 시각은 2026-01-09 15:00 UTC입니다.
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
    /// run을 만듭니다.
    /// </summary>
    /// <param name="status">run 상태.</param>
    /// <param name="trigger">run을 시작한 계기.</param>
    /// <param name="finishedAt">끝난 UTC 시각. 실행 중이면 null.</param>
    /// <param name="startedAt">시작한 UTC 시각. null이면 기본 예정 시각입니다.</param>
    /// <returns>run.</returns>
    private static Run NewRun(
        RunStatus status,
        RunTrigger trigger = RunTrigger.Scheduled,
        DateTime? finishedAt = null,
        DateTime? startedAt = null) => new()
        {
            Status = status,
            Trigger = trigger,
            StartedAt = startedAt ?? Scheduled,
            FinishedAt = finishedAt,
        };

    /// <summary>
    /// 하루 간격이면 가장 최근에 지난 예정 시각이 KST 자정 경계에서 바뀌는지 확인합니다.
    /// </summary>
    /// <param name="nowUtc">현재 UTC 시각.</param>
    /// <param name="expectedUtc">기대하는 예정 UTC 시각.</param>
    [Test]
    [Arguments("2026-01-09T14:59:59Z", "2026-01-08T15:00:00Z")]
    [Arguments("2026-01-09T15:00:00Z", "2026-01-09T15:00:00Z")]
    [Arguments("2026-01-10T14:59:59Z", "2026-01-09T15:00:00Z")]
    public async Task LastScheduledUtc_DailyAtMidnight_ChangesAtKstMidnight(string nowUtc, string expectedUtc)
    {
        // Act
        // 가장 최근에 지난 예정 시각을 구합니다.
        DateTime scheduled = RunSchedule.LastScheduledUtc(DateTime.Parse(nowUtc).ToUniversalTime(), Defaults);

        // Assert
        // 그 시각 직전의 KST 자정이어야 합니다.
        await Assert.That(scheduled).IsEqualTo(DateTime.Parse(expectedUtc).ToUniversalTime());
    }

    /// <summary>
    /// 자정이 아닌 기준 시각의 경계를 지키는지 확인합니다.
    /// </summary>
    [Test]
    public async Task LastScheduledUtc_NonMidnightTime_ChangesAtThatTime()
    {
        // Arrange
        // 09:30 KST(= 00:30 UTC) 설정을 준비합니다.
        var options = new CollectionOptions { TimeKst = new TimeOnly(9, 30) };

        // Act
        // 그 시각 1초 전과 정각에 구합니다.
        DateTime before = RunSchedule.LastScheduledUtc(Utc(10, 0, 29, 59), options);
        DateTime atScheduled = RunSchedule.LastScheduledUtc(Utc(10, 0, 30), options);

        // Assert
        // 1초 전에는 전날, 정각에는 그날의 예정 시각이어야 합니다.
        await Assert.That(before).IsEqualTo(Utc(9, 0, 30));
        await Assert.That(atScheduled).IsEqualTo(Utc(10, 0, 30));
    }

    /// <summary>
    /// 하루를 나누어떨어지는 간격이면 날마다 같은 시각들이 예정 시각인지 확인합니다.
    /// </summary>
    [Test]
    public async Task LastScheduledUtc_IntervalDividingDay_SameTimesEveryDay()
    {
        // Arrange
        // 00:00 KST부터 6시간마다(KST 00·06·12·18시 = UTC 15·21·03·09시) 수집하는 설정을 준비합니다.
        var options = new CollectionOptions { Interval = TimeSpan.FromHours(6) };

        // Act
        // 서로 다른 날의 두 시각에서 구합니다.
        DateTime first = RunSchedule.LastScheduledUtc(Utc(20, 4), options);
        DateTime second = RunSchedule.LastScheduledUtc(Utc(25, 23, 59), options);

        // Assert
        // 각각 UTC 03시와 21시여야 합니다.
        await Assert.That(first).IsEqualTo(Utc(20, 3));
        await Assert.That(second).IsEqualTo(Utc(25, 21));
    }

    /// <summary>
    /// 하루를 나누어떨어지지 않는 간격이면 2026-01-01 기준 시각부터 끊김 없이 이어지는지 확인합니다.
    /// </summary>
    [Test]
    public async Task LastScheduledUtc_IntervalNotDividingDay_ContinuesFromAnchor()
    {
        // Arrange
        // 00:00 KST부터 7시간마다 수집하는 설정을 준비합니다. 첫 예정 시각은 2026-01-01 00:00 KST(= 2025-12-31 15:00 UTC)입니다.
        var options = new CollectionOptions { Interval = TimeSpan.FromHours(7) };
        var anchor = new DateTime(2025, 12, 31, 15, 0, 0, DateTimeKind.Utc);

        // Act
        // 열 번째 간격이 지나고 한 시간 뒤에 구합니다.
        DateTime scheduled = RunSchedule.LastScheduledUtc(anchor.AddHours(71), options);

        // Assert
        // 기준 시각에서 간격 열 번 뒤여야 합니다.
        await Assert.That(scheduled).IsEqualTo(anchor.AddHours(70));
    }

    /// <summary>
    /// 기준 날짜 전의 시각에서도 지금 이하이면서 간격 하나 안쪽인 예정 시각을 구하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task LastScheduledUtc_BeforeAnchor_CountsBackward()
    {
        // Arrange
        // 7시간 간격과 기준 날짜보다 앞선 시각을 준비합니다.
        var options = new CollectionOptions { Interval = TimeSpan.FromHours(7) };
        var anchor = new DateTime(2025, 12, 31, 15, 0, 0, DateTimeKind.Utc);
        DateTime now = anchor.AddHours(-71);

        // Act
        // 예정 시각을 구합니다.
        DateTime scheduled = RunSchedule.LastScheduledUtc(now, options);

        // Assert
        // 기준 시각에서 간격 열한 번 앞이어야 합니다.
        await Assert.That(scheduled).IsEqualTo(anchor.AddHours(-77));
    }

    /// <summary>
    /// 이번 예정분의 run이 없으면 바로 실행하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_NoRunsSinceSchedule_RunsNow()
    {
        // Act
        // 예정 시각에, 그리고 그 뒤 몇 시간 지나 판단합니다.
        ScheduleDecision atScheduled = RunSchedule.Decide(Scheduled, Defaults, []);
        ScheduleDecision later = RunSchedule.Decide(Scheduled.AddHours(20), Defaults, []);

        // Assert
        // 둘 다 지금 실행해야 합니다.
        await Assert.That(atScheduled.IsDueNow).IsTrue();
        await Assert.That(later.IsDueNow).IsTrue();
    }

    /// <summary>
    /// 이번 예정분을 성공했으면 다음 예정 시각까지 기다리는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_SucceededSinceSchedule_WaitsUntilNextScheduled()
    {
        // Arrange
        // 예정 시각에 시작해 성공한 run을 준비합니다.
        Run[] runs = [NewRun(RunStatus.Succeeded, finishedAt: Utc(9, 16))];

        // Act
        // 성공 뒤에 판단합니다.
        ScheduleDecision decision = RunSchedule.Decide(Utc(9, 20), Defaults, runs);

        // Assert
        // 다음 예정 시각까지 기다려야 합니다.
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(NextScheduled);
    }

    /// <summary>
    /// 예정 시각 뒤에 시작해 성공한 수동 run도 이번 예정분을 채우는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_ManualSucceededSinceSchedule_WaitsUntilNextScheduled()
    {
        // Arrange
        // 예정 시각 뒤에 시작해 성공한 수동 run을 준비합니다.
        Run[] runs = [NewRun(RunStatus.Succeeded, RunTrigger.Manual, Utc(9, 18), startedAt: Utc(9, 17))];

        // Act
        // 판단합니다.
        ScheduleDecision decision = RunSchedule.Decide(Utc(9, 20), Defaults, runs);

        // Assert
        // 다음 예정 시각까지 기다려야 합니다.
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(NextScheduled);
    }

    /// <summary>
    /// 예정 시각 전에 시작해 성공한 run은 이번 예정분을 채우지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_SucceededBeforeSchedule_RunsNow()
    {
        // Arrange
        // 예정 시각 1분 전에 시작해 예정 시각 뒤에 성공한 수동 run을 준비합니다.
        Run[] runs = [NewRun(RunStatus.Succeeded, RunTrigger.Manual, Utc(9, 15, 1), startedAt: Utc(9, 14, 59))];

        // Act
        // 예정 시각 뒤에 판단합니다.
        ScheduleDecision decision = RunSchedule.Decide(Utc(9, 15, 2), Defaults, runs);

        // Assert
        // 지금 실행해야 합니다.
        await Assert.That(decision.IsDueNow).IsTrue();
    }

    /// <summary>
    /// 자정이 아닌 기준 시각에서 성공한 뒤에는 다음 날 그 시각까지 기다리는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_NonMidnightTimeAfterSuccess_WaitsUntilNextScheduled()
    {
        // Arrange
        // 09:30 KST 설정과 그날 예정 시각 뒤에 성공한 run을 준비합니다.
        var options = new CollectionOptions { TimeKst = new TimeOnly(9, 30) };
        Run[] runs = [NewRun(RunStatus.Succeeded, finishedAt: Utc(10, 1), startedAt: Utc(10, 0, 30))];

        // Act
        // 성공 뒤에 판단합니다.
        ScheduleDecision decision = RunSchedule.Decide(Utc(10, 2), options, runs);

        // Assert
        // 다음 날 09:30 KST(= 00:30 UTC)까지 기다려야 합니다.
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(Utc(11, 0, 30));
    }

    /// <summary>
    /// 짧은 간격에서 성공한 뒤에는 간격 하나 뒤의 예정 시각까지 기다리는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_ShortIntervalAfterSuccess_WaitsOneInterval()
    {
        // Arrange
        // 6시간 간격 설정과 예정 시각에 성공한 run을 준비합니다.
        var options = new CollectionOptions { Interval = TimeSpan.FromHours(6) };
        Run[] runs = [NewRun(RunStatus.Succeeded, finishedAt: Utc(9, 16))];

        // Act
        // 판단합니다.
        ScheduleDecision decision = RunSchedule.Decide(Utc(9, 17), options, runs);

        // Assert
        // 6시간 뒤 예정 시각까지 기다려야 합니다.
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(Scheduled.AddHours(6));
    }

    /// <summary>
    /// 성공한 run과 실행 중인 run이 함께 있으면 성공을 우선하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_SucceededAndRunning_SucceededWins()
    {
        // Arrange
        // 실행 중인 run과 성공한 run을 준비합니다.
        Run[] runs =
        [
            NewRun(RunStatus.Running),
            NewRun(RunStatus.Succeeded, finishedAt: Utc(9, 16)),
        ];

        // Act
        // 판단합니다.
        ScheduleDecision decision = RunSchedule.Decide(Utc(9, 20), Defaults, runs);

        // Assert
        // 다음 예정 시각까지 기다려야 합니다.
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(NextScheduled);
    }

    /// <summary>
    /// 다른 run이 실행 중이면 잠시 뒤 다시 확인하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_Running_RechecksAfterRunningRecheckDelay()
    {
        // Arrange
        // 실행 중인 run을 준비합니다.
        DateTime now = Utc(9, 20);
        Run[] runs = [NewRun(RunStatus.Running)];

        // Act
        // 판단합니다.
        ScheduleDecision decision = RunSchedule.Decide(now, Defaults, runs);

        // Assert
        // 재확인 간격 뒤까지 기다려야 합니다.
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(now + RunSchedule.RunningRecheckDelay);
    }

    /// <summary>
    /// 예정 시각 전에 시작해 아직 실행 중인 run도 새 run 시작을 미루게 하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_RunningStartedBeforeSchedule_RechecksAfterRunningRecheckDelay()
    {
        // Arrange
        // 예정 시각 10분 전에 시작해 아직 실행 중인 run을 준비합니다.
        DateTime now = Utc(9, 15, 5);
        Run[] runs = [NewRun(RunStatus.Running, startedAt: Utc(9, 14, 50))];

        // Act
        // 판단합니다.
        ScheduleDecision decision = RunSchedule.Decide(now, Defaults, runs);

        // Assert
        // 재확인 간격 뒤까지 기다려야 합니다.
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(now + RunSchedule.RunningRecheckDelay);
    }

    /// <summary>
    /// 실행 중이라는 판단이 횟수 소진과 재시도 간격보다 먼저인지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_Running_TakesPrecedenceOverMaxRunsAndRetryInterval()
    {
        // Arrange
        // 방금 끝난 실패 4회와 실행 중인 run을 준비합니다.
        DateTime now = Utc(9, 20);
        List<Run> runs = Enumerable.Range(0, 4)
            .Select(_ => NewRun(RunStatus.Failed, finishedAt: now))
            .Append(NewRun(RunStatus.Running))
            .ToList();

        // Act
        // 판단합니다.
        ScheduleDecision decision = RunSchedule.Decide(now, Defaults, runs);

        // Assert
        // 재확인 간격 뒤까지 기다려야 합니다.
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(now + RunSchedule.RunningRecheckDelay);
    }

    /// <summary>
    /// 이번 예정분의 자동 실행 횟수를 다 썼으면 다음 예정 시각까지 기다리는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_MaxScheduledRunsReached_WaitsUntilNextScheduled()
    {
        // Arrange
        // 예정 시각당 2회 설정과 자동 실행 실패 2회를 준비합니다.
        var options = new CollectionOptions { MaxRunsPerSchedule = 2, RetryInterval = TimeSpan.FromMinutes(1) };
        Run[] runs =
        [
            NewRun(RunStatus.Failed, finishedAt: Utc(9, 16)),
            NewRun(RunStatus.Failed, finishedAt: Utc(9, 17)),
        ];

        // Act
        // 재시도 간격이 지난 뒤 판단합니다.
        ScheduleDecision decision = RunSchedule.Decide(Utc(9, 23), options, runs);

        // Assert
        // 다음 예정 시각까지 기다려야 합니다.
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(NextScheduled);
    }

    /// <summary>
    /// 직전 예정분의 자동 실행은 이번 예정분의 횟수에 넣지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_ScheduledRunsBeforeSchedule_DoNotConsumeMaxRuns()
    {
        // Arrange
        // 예정 시각당 2회 설정과, 직전 예정분에 실패한 자동 실행 2회를 준비합니다.
        var options = new CollectionOptions { MaxRunsPerSchedule = 2 };
        Run[] runs =
        [
            NewRun(RunStatus.Failed, finishedAt: Utc(8, 16), startedAt: Utc(8, 15)),
            NewRun(RunStatus.Failed, finishedAt: Utc(8, 18), startedAt: Utc(8, 17)),
        ];

        // Act
        // 이번 예정 시각에 판단합니다.
        ScheduleDecision decision = RunSchedule.Decide(Scheduled, options, runs);

        // Assert
        // 지금 실행해야 합니다.
        await Assert.That(decision.IsDueNow).IsTrue();
    }

    /// <summary>
    /// 수동 실행 실패는 자동 실행 횟수에 넣지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_ManualFailures_DoNotConsumeMaxRuns()
    {
        // Arrange
        // 예정 시각당 2회 설정과 수동 실패 3회, 자동 실패 1회를 준비합니다.
        var options = new CollectionOptions { MaxRunsPerSchedule = 2, RetryInterval = TimeSpan.FromMinutes(1) };
        Run[] runs =
        [
            NewRun(RunStatus.Failed, RunTrigger.Manual, Utc(9, 16)),
            NewRun(RunStatus.Failed, RunTrigger.Manual, Utc(9, 17)),
            NewRun(RunStatus.Failed, RunTrigger.Manual, Utc(9, 18)),
            NewRun(RunStatus.Failed, RunTrigger.Scheduled, Utc(9, 19)),
        ];

        // Act
        // 재시도 간격이 지난 뒤 판단합니다.
        ScheduleDecision decision = RunSchedule.Decide(Utc(9, 23), options, runs);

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
        Run[] runs = [NewRun(RunStatus.Failed, finishedAt: finished)];

        // Act
        // 30분 뒤에 판단합니다.
        ScheduleDecision decision = RunSchedule.Decide(Utc(9, 16, 30), Defaults, runs);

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
        Run[] runs = [NewRun(RunStatus.Failed, finishedAt: finished)];

        // Act
        // 재시도 시각에 판단합니다.
        ScheduleDecision decision = RunSchedule.Decide(finished + Defaults.RetryInterval, Defaults, runs);

        // Assert
        // 지금 실행해야 합니다.
        await Assert.That(decision.IsDueNow).IsTrue();
    }

    /// <summary>
    /// 수동 실행이 실패한 시각도 재시도 간격의 기준이 되는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_ManualFailedRunFinishedAt_DelaysRetry()
    {
        // Arrange
        // 방금 실패한 수동 run을 준비합니다.
        DateTime finished = Utc(9, 16);
        Run[] runs = [NewRun(RunStatus.Failed, RunTrigger.Manual, finished)];

        // Act
        // 30분 뒤에 판단합니다.
        ScheduleDecision decision = RunSchedule.Decide(Utc(9, 16, 30), Defaults, runs);

        // Assert
        // 재시도 시각까지 기다려야 합니다.
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(finished + Defaults.RetryInterval);
    }

    /// <summary>
    /// 끝난 run이 여럿이면 가장 늦게 끝난 시각을 재시도 기준으로 쓰는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_SeveralFinishedRuns_UsesLatestFinishedAt()
    {
        // Arrange
        // 끝난 시각이 다른 실패 run 둘을 준비합니다.
        Run[] runs =
        [
            NewRun(RunStatus.Failed, finishedAt: Utc(9, 18)),
            NewRun(RunStatus.Aborted, finishedAt: Utc(9, 16)),
        ];

        // Act
        // 판단합니다.
        ScheduleDecision decision = RunSchedule.Decide(Utc(9, 18, 30), Defaults, runs);

        // Assert
        // 늦게 끝난 run 기준 재시도 시각까지 기다려야 합니다.
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(Utc(9, 18) + Defaults.RetryInterval);
    }

    /// <summary>
    /// 재시도 시각이 다음 예정 시각을 넘으면 다음 예정 시각까지만 기다리는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_RetryTimePastNextSchedule_IsCappedAtNextSchedule()
    {
        // Arrange
        // 다음 예정 시각 30분 전에 실패한 run을 준비합니다.
        DateTime finished = NextScheduled.AddMinutes(-30);
        Run[] runs = [NewRun(RunStatus.Failed, finishedAt: finished)];

        // Act
        // 판단합니다.
        ScheduleDecision decision = RunSchedule.Decide(finished.AddMinutes(1), Defaults, runs);

        // Assert
        // 다음 예정 시각까지 기다려야 합니다.
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(NextScheduled);
    }

    /// <summary>
    /// 예정 시각 전에 시작한 run이 실패한 시각은 이번 예정분의 재시도를 미루지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Decide_FailureStartedBeforeSchedule_DoesNotDelay()
    {
        // Arrange
        // 예정 시각 전에 시작해 예정 시각 뒤에 실패한 run을 준비합니다.
        Run[] runs = [NewRun(RunStatus.Failed, finishedAt: Utc(9, 15, 1), startedAt: Utc(9, 14, 59))];

        // Act
        // 예정 시각 뒤에 판단합니다.
        ScheduleDecision decision = RunSchedule.Decide(Utc(9, 15, 2), Defaults, runs);

        // Assert
        // 지금 실행해야 합니다.
        await Assert.That(decision.IsDueNow).IsTrue();
    }

    /// <summary>
    /// 자동 실행 횟수가 남아 있으면 기회가 남은 것으로 보는지 확인합니다.
    /// </summary>
    [Test]
    public async Task HasAttemptLeft_ScheduledRunsBelowMax_ReturnsTrue()
    {
        // Arrange
        // 자동 실행 실패 3회와 수동 실패 2회를 준비합니다.
        Run[] runs =
        [
            NewRun(RunStatus.Failed, finishedAt: Utc(9, 16)),
            NewRun(RunStatus.Failed, finishedAt: Utc(9, 17)),
            NewRun(RunStatus.Failed, finishedAt: Utc(9, 18)),
            NewRun(RunStatus.Failed, RunTrigger.Manual, Utc(9, 19)),
            NewRun(RunStatus.Failed, RunTrigger.Manual, Utc(9, 20)),
        ];

        // Act
        // 기회가 남았는지 확인합니다.
        bool hasAttemptLeft = RunSchedule.HasAttemptLeft(Utc(9, 21), Defaults, Scheduled, runs);

        // Assert
        // 남아 있어야 합니다.
        await Assert.That(hasAttemptLeft).IsTrue();
    }

    /// <summary>
    /// 자동 실행 횟수를 다 썼으면 그 예정분의 run이 실행 중일 때만 기회가 남은 것으로 보는지 확인합니다.
    /// </summary>
    [Test]
    public async Task HasAttemptLeft_MaxScheduledRunsReached_DependsOnRunningRun()
    {
        // Arrange
        // 자동 실행 실패 4회를 준비하고, 실행 중인 run을 더한 목록도 준비합니다.
        List<Run> failed = Enumerable.Range(0, 4)
            .Select(i => NewRun(RunStatus.Failed, finishedAt: Utc(9, 16 + i)))
            .ToList();
        List<Run> failedAndRunning = failed.Append(NewRun(RunStatus.Running, RunTrigger.Manual)).ToList();

        // Act
        // 두 경우에 기회가 남았는지 확인합니다.
        bool withoutRunning = RunSchedule.HasAttemptLeft(Utc(9, 21), Defaults, Scheduled, failed);
        bool withRunning = RunSchedule.HasAttemptLeft(Utc(9, 21), Defaults, Scheduled, failedAndRunning);

        // Assert
        // 실행 중인 run이 있을 때만 남아 있어야 합니다.
        await Assert.That(withoutRunning).IsFalse();
        await Assert.That(withRunning).IsTrue();
    }

    /// <summary>
    /// 다음 예정 시각이 지난 예정분은 그 예정분의 run이 실행 중일 때만 기회가 남은 것으로 보는지 확인합니다.
    /// </summary>
    [Test]
    public async Task HasAttemptLeft_PastNextSchedule_OnlyWhileItsRunIsRunning()
    {
        // Arrange
        // 실패한 run 하나와 실행 중인 run 하나를 준비합니다.
        Run[] failed = [NewRun(RunStatus.Failed, finishedAt: Utc(9, 16))];
        Run[] running = [NewRun(RunStatus.Running)];

        // Act
        // 다음 예정 시각이 지난 뒤 확인합니다.
        bool afterFailure = RunSchedule.HasAttemptLeft(NextScheduled, Defaults, Scheduled, failed);
        bool whileRunning = RunSchedule.HasAttemptLeft(NextScheduled, Defaults, Scheduled, running);

        // Assert
        // 실행 중일 때만 남아 있어야 합니다.
        await Assert.That(afterFailure).IsFalse();
        await Assert.That(whileRunning).IsTrue();
    }
}
