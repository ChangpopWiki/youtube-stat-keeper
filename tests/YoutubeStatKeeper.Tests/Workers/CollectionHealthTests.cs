using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Service.Workers;

namespace YoutubeStatKeeper.Tests.Workers;

/// <summary>
/// <see cref="CollectionHealth"/>의 수집 상태 판정을 검증하는 테스트입니다.
/// 기본 설정의 재시도 기간은 RetryInterval 1시간 × 4회 = 4시간입니다.
/// </summary>
public class CollectionHealthTests
{
    /// <summary>
    /// 수집 시각만 바꾼 설정을 만듭니다.
    /// </summary>
    /// <param name="timeKst">일일 수집 시각(KST, HH:mm).</param>
    /// <returns>수집 설정.</returns>
    private static CollectionOptions OptionsAt(string timeKst = "00:00") => new() { TimeKst = TimeOnly.Parse(timeKst) };

    /// <summary>
    /// UTC 시각을 만듭니다.
    /// </summary>
    /// <param name="year">연.</param>
    /// <param name="month">월.</param>
    /// <param name="day">일.</param>
    /// <param name="hour">시.</param>
    /// <param name="minute">분.</param>
    /// <param name="second">초.</param>
    /// <returns>UTC 시각.</returns>
    private static DateTime Utc(int year, int month, int day, int hour = 0, int minute = 0, int second = 0) =>
        new(year, month, day, hour, minute, second, DateTimeKind.Utc);

    /// <summary>
    /// 주어진 스냅숏 날짜의 성공 run을 만듭니다.
    /// </summary>
    /// <param name="year">연.</param>
    /// <param name="month">월.</param>
    /// <param name="day">일.</param>
    /// <returns>성공 run.</returns>
    private static CollectionRun SucceededRun(int year, int month, int day) => new()
    {
        SnapshotDate = new DateOnly(year, month, day),
        Trigger = CollectionRunTrigger.Scheduled,
        Status = CollectionRunStatus.Succeeded,
        StartedAt = Utc(year, month, day),
    };

    /// <summary>
    /// 기대 날짜의 run을 만듭니다.
    /// </summary>
    /// <param name="status">run의 상태.</param>
    /// <param name="snapshotDate">스냅숏 날짜(KST).</param>
    /// <returns>자동 실행 run.</returns>
    private static CollectionRun ScheduledRun(CollectionRunStatus status, DateOnly snapshotDate) => new()
    {
        SnapshotDate = snapshotDate,
        Trigger = CollectionRunTrigger.Scheduled,
        Status = status,
        StartedAt = Utc(2026, 10, 4, 15),
    };

    /// <summary>
    /// 성공한 run이 없으면 비정상이고 기대 날짜를 알려 주는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Evaluate_NoRun_UnhealthyWithExpectedDate()
    {
        // Act
        // 2026-10-05 12:00 UTC(= 21:00 KST)에 판정합니다. 예정 00:00 KST이므로 기대 날짜는 10-05입니다.
        HealthEvaluation evaluation = CollectionHealth.Evaluate(Utc(2026, 10, 5, 12), OptionsAt(), null, []);

        // Assert
        // 비정상이고 기대 날짜는 10-05여야 합니다.
        await Assert.That(evaluation.IsHealthy).IsFalse();
        await Assert.That(evaluation.ExpectedSnapshotDate).IsEqualTo(new DateOnly(2026, 10, 5));
    }

    /// <summary>
    /// 오늘 스냅숏이 성공했으면 정상인지 확인합니다.
    /// </summary>
    [Test]
    public async Task Evaluate_TodaysSnapshot_Healthy()
    {
        // Act
        // 오늘 성공 run으로 판정합니다.
        HealthEvaluation evaluation = CollectionHealth.Evaluate(Utc(2026, 10, 5, 12), OptionsAt(), SucceededRun(2026, 10, 5), []);

        // Assert
        // 정상이고 최신 수집 완료여야 합니다.
        await Assert.That(evaluation.IsHealthy).IsTrue();
        await Assert.That(evaluation.Reason).IsEqualTo("최신 수집 완료");
    }

    /// <summary>
    /// 기대 날짜보다 뒤의 스냅숏이 있어도 정상인지 확인합니다.
    /// </summary>
    [Test]
    public async Task Evaluate_FutureSnapshot_Healthy()
    {
        // Act & Assert
        // 내일 날짜의 성공 run도 정상이어야 합니다.
        await Assert.That(CollectionHealth.Evaluate(Utc(2026, 10, 5, 12), OptionsAt(), SucceededRun(2026, 10, 6), []).IsHealthy)
            .IsTrue();
    }

    /// <summary>
    /// 오늘 예정 시각 전이면 어제 성공으로 정상인지 확인합니다.
    /// </summary>
    [Test]
    public async Task Evaluate_BeforeTodaysScheduleWithYesterdaySuccess_Healthy()
    {
        // Act
        // 10-05 00:00 UTC(= 09:00 KST)는 예정 09:30 KST 전이므로 기대 날짜는 10-04입니다.
        HealthEvaluation evaluation = CollectionHealth.Evaluate(
            Utc(2026, 10, 5, 0), OptionsAt("09:30"), SucceededRun(2026, 10, 4), []);

        // Assert
        // 정상이고 기대 날짜는 10-04여야 합니다.
        await Assert.That(evaluation.IsHealthy).IsTrue();
        await Assert.That(evaluation.ExpectedSnapshotDate).IsEqualTo(new DateOnly(2026, 10, 4));
    }

    /// <summary>
    /// 오늘 예정 시각 전이라도 이틀 전 성공이면 비정상인지 확인합니다.
    /// </summary>
    [Test]
    public async Task Evaluate_BeforeTodaysScheduleWithTwoDayOldSuccess_Unhealthy()
    {
        // Act
        // 이틀 전 성공 run으로 판정합니다.
        HealthEvaluation evaluation = CollectionHealth.Evaluate(
            Utc(2026, 10, 5, 0), OptionsAt("09:30"), SucceededRun(2026, 10, 3), []);

        // Assert
        // 비정상이고 기대 날짜는 10-04여야 합니다.
        await Assert.That(evaluation.IsHealthy).IsFalse();
        await Assert.That(evaluation.ExpectedSnapshotDate).IsEqualTo(new DateOnly(2026, 10, 4));
    }

    /// <summary>
    /// 예정 시각 정각에는 오늘을 기대하고, 어제 성공은 진행 중으로 보는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Evaluate_ExactlyAtDueTime_ExpectsTodayAndTreatsYesterdayAsInProgress()
    {
        // Act
        // 09:30 KST(= 00:30 UTC) 정각에 판정합니다.
        HealthEvaluation evaluation = CollectionHealth.Evaluate(
            Utc(2026, 10, 5, 0, 30), OptionsAt("09:30"), SucceededRun(2026, 10, 4), []);

        // Assert
        // 기대 날짜는 오늘이고, 진행 중으로 정상이어야 합니다.
        await Assert.That(evaluation.ExpectedSnapshotDate).IsEqualTo(new DateOnly(2026, 10, 5));
        await Assert.That(evaluation.IsHealthy).IsTrue();
        await Assert.That(evaluation.Reason).IsEqualTo("오늘 수집 진행 중");
    }

    /// <summary>
    /// 예정 시각 1초 전에는 어제를 기대하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Evaluate_OneSecondBeforeDueTime_ExpectsYesterday()
    {
        // Act
        // 예정 시각 1초 전에 판정합니다.
        HealthEvaluation evaluation = CollectionHealth.Evaluate(
            Utc(2026, 10, 5, 0, 29, 59), OptionsAt("09:30"), SucceededRun(2026, 10, 4), []);

        // Assert
        // 기대 날짜는 어제이고 최신 수집 완료여야 합니다.
        await Assert.That(evaluation.ExpectedSnapshotDate).IsEqualTo(new DateOnly(2026, 10, 4));
        await Assert.That(evaluation.Reason).IsEqualTo("최신 수집 완료");
    }

    /// <summary>
    /// 자정 KST 예정 시각이 전날 UTC 15:00에 해당하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Evaluate_MidnightSchedule_DueIsPreviousUtcDay()
    {
        // Act
        // 10-04 15:00 UTC(= 10-05 00:00 KST) 정각과 그 1초 전에 판정합니다.
        HealthEvaluation atDue = CollectionHealth.Evaluate(Utc(2026, 10, 4, 15), OptionsAt(), SucceededRun(2026, 10, 4), []);
        HealthEvaluation before = CollectionHealth.Evaluate(
            Utc(2026, 10, 4, 14, 59, 59), OptionsAt(), SucceededRun(2026, 10, 4), []);

        // Assert
        // 정각부터 10-05를 기대하고 정상이어야 하며, 1초 전에는 10-04를 기대해야 합니다.
        await Assert.That(atDue.ExpectedSnapshotDate).IsEqualTo(new DateOnly(2026, 10, 5));
        await Assert.That(atDue.IsHealthy).IsTrue();
        await Assert.That(before.ExpectedSnapshotDate).IsEqualTo(new DateOnly(2026, 10, 4));
    }

    /// <summary>
    /// 재시도 기간 끝 1초 전까지는 정상이고, 끝 시각부터는 비정상인지 확인합니다.
    /// </summary>
    [Test]
    public async Task Evaluate_RetryWindowBoundary_HealthyInsideAndUnhealthyAtEnd()
    {
        // Arrange
        // 예정 시각(00:00 KST 10-05)과 4시간 재시도 기간, 어제 성공 run을 준비합니다.
        DateTime due = Utc(2026, 10, 4, 15);
        TimeSpan window = TimeSpan.FromHours(4);
        CollectionRun yesterday = SucceededRun(2026, 10, 4);

        // Act
        // 기간 끝 1초 전과 끝 시각에 판정합니다.
        HealthEvaluation inside = CollectionHealth.Evaluate(due + window - TimeSpan.FromSeconds(1), OptionsAt(), yesterday, []);
        HealthEvaluation atEnd = CollectionHealth.Evaluate(due + window, OptionsAt(), yesterday, []);

        // Assert
        // 안쪽은 정상, 끝 시각은 비정상이고 사유에 기대 날짜가 있어야 합니다.
        await Assert.That(inside.IsHealthy).IsTrue();
        await Assert.That(atEnd.IsHealthy).IsFalse();
        await Assert.That(atEnd.Reason).Contains("2026-10-05");
    }

    /// <summary>
    /// 재시도 기간이 설정의 간격과 횟수를 따르는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Evaluate_CustomRetryOptions_WindowFollowsOptions()
    {
        // Arrange
        // 30분 × 2회 = 1시간 기간의 설정을 준비합니다.
        CollectionOptions options = OptionsAt();
        options.RetryInterval = TimeSpan.FromMinutes(30);
        options.MaxRunsPerDay = 2;
        DateTime due = Utc(2026, 10, 4, 15);

        // Act & Assert
        // 59분까지는 정상, 60분부터는 비정상이어야 합니다.
        await Assert.That(CollectionHealth.Evaluate(due.AddMinutes(59), options, SucceededRun(2026, 10, 4), []).IsHealthy)
            .IsTrue();
        await Assert.That(CollectionHealth.Evaluate(due.AddMinutes(60), options, SucceededRun(2026, 10, 4), []).IsHealthy)
            .IsFalse();
    }

    /// <summary>
    /// 재시도 기간 안이라도 이틀 전 성공이면 비정상인지 확인합니다.
    /// </summary>
    [Test]
    public async Task Evaluate_TwoDayOldSuccessDuringWindow_Unhealthy()
    {
        // Act & Assert
        // 예정 시각 10분 뒤에 이틀 전 성공 run으로 판정하면 비정상이어야 합니다.
        DateTime due = Utc(2026, 10, 4, 15);
        await Assert.That(CollectionHealth.Evaluate(due.AddMinutes(10), OptionsAt(), SucceededRun(2026, 10, 3), []).IsHealthy)
            .IsFalse();
    }
    /// <summary>
    /// 재시도 기간 안이라도 자동 실행 횟수를 다 쓰고 모두 실패했으면 바로 비정상으로 보는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Evaluate_AttemptsExhaustedDuringWindow_Unhealthy()
    {
        // Arrange
        // 예정 시각(00:00 KST 10-05) 3시간 10분 뒤, 오늘 자동 실행 4회가 모두 실패한 상태를 준비합니다.
        DateTime now = Utc(2026, 10, 4, 18, 10);
        List<CollectionRun> runs = Enumerable.Range(0, 4)
            .Select(_ => ScheduledRun(CollectionRunStatus.Failed, new DateOnly(2026, 10, 5)))
            .ToList();

        // Act
        // 어제 성공 run으로 판정합니다.
        HealthEvaluation evaluation = CollectionHealth.Evaluate(now, OptionsAt(), SucceededRun(2026, 10, 4), runs);

        // Assert
        // 더 시도하지 않으므로 기간이 끝나기 전에도 비정상이어야 합니다.
        await Assert.That(evaluation.IsHealthy).IsFalse();
        await Assert.That(evaluation.Reason).Contains("2026-10-05");
    }

    /// <summary>
    /// 자동 실행 횟수를 다 썼어도 마지막 run이 실행 중이면 진행 중으로 보는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Evaluate_LastAttemptStillRunningDuringWindow_Healthy()
    {
        // Arrange
        // 자동 실패 3회 뒤 네 번째 run이 실행 중인 상태를 준비합니다.
        DateTime now = Utc(2026, 10, 4, 18, 10);
        List<CollectionRun> runs = Enumerable.Range(0, 3)
            .Select(_ => ScheduledRun(CollectionRunStatus.Failed, new DateOnly(2026, 10, 5)))
            .Append(ScheduledRun(CollectionRunStatus.Running, new DateOnly(2026, 10, 5)))
            .ToList();

        // Act
        // 어제 성공 run으로 판정합니다.
        HealthEvaluation evaluation = CollectionHealth.Evaluate(now, OptionsAt(), SucceededRun(2026, 10, 4), runs);

        // Assert
        // 결과가 아직 나오지 않았으므로 정상이어야 합니다.
        await Assert.That(evaluation.IsHealthy).IsTrue();
        await Assert.That(evaluation.Reason).IsEqualTo("오늘 수집 진행 중");
    }

    /// <summary>
    /// 실행 중인 run이 있어도 재시도 기간이 끝나면 비정상으로 보는지 확인합니다. 스케줄러나 run이 멈춘 경우를 잡는 상한입니다.
    /// </summary>
    [Test]
    public async Task Evaluate_RunStillRunningAfterWindow_Unhealthy()
    {
        // Arrange
        // 예정 시각 4시간 뒤에도 오늘 run이 실행 중인 상태를 준비합니다.
        DateTime now = Utc(2026, 10, 4, 19);
        CollectionRun[] runs = [ScheduledRun(CollectionRunStatus.Running, new DateOnly(2026, 10, 5))];

        // Act & Assert
        // 어제 성공 run으로 판정하면 비정상이어야 합니다.
        await Assert.That(CollectionHealth.Evaluate(now, OptionsAt(), SucceededRun(2026, 10, 4), runs).IsHealthy).IsFalse();
    }

    /// <summary>
    /// 재시도 기간이 자정을 넘겨도, 기대 날짜가 지나면 그 날짜의 run이 실행 중일 때만 진행 중으로 보는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Evaluate_WindowCrossesMidnight_HealthyOnlyWhileExpectedDateRunIsRunning()
    {
        // Arrange
        // 예정 23:00 KST에서 10-05 00:30 KST(= 10-04 15:30 UTC)는 재시도 기간 안이지만 기대 날짜 10-04는 이미 지났습니다.
        DateTime now = Utc(2026, 10, 4, 15, 30);
        CollectionOptions options = OptionsAt("23:00");
        CollectionRun[] failed = [ScheduledRun(CollectionRunStatus.Failed, new DateOnly(2026, 10, 4))];
        CollectionRun[] running = [ScheduledRun(CollectionRunStatus.Running, new DateOnly(2026, 10, 4))];

        // Act
        // 그제 성공 run으로, 실패만 있는 경우와 실행 중인 경우를 판정합니다.
        HealthEvaluation afterFailure = CollectionHealth.Evaluate(now, options, SucceededRun(2026, 10, 3), failed);
        HealthEvaluation whileRunning = CollectionHealth.Evaluate(now, options, SucceededRun(2026, 10, 3), running);

        // Assert
        // 기대 날짜는 10-04이고, 자정이 지나 더 시도하지 않으면 비정상, 실행 중이면 정상이어야 합니다.
        await Assert.That(afterFailure.ExpectedSnapshotDate).IsEqualTo(new DateOnly(2026, 10, 4));
        await Assert.That(afterFailure.IsHealthy).IsFalse();
        await Assert.That(whileRunning.IsHealthy).IsTrue();
    }

    /// <summary>
    /// 기대 날짜가 가장 최근에 지난 예정 시각의 KST 날짜인지 확인합니다.
    /// </summary>
    [Test]
    public async Task ExpectedSnapshotDate_AroundDueTime_FollowsLastPassedSchedule()
    {
        // Act
        // 예정 09:30 KST(= 00:30 UTC)의 1초 전과 정각에 기대 날짜를 구합니다.
        DateOnly before = CollectionHealth.ExpectedSnapshotDate(Utc(2026, 10, 5, 0, 29, 59), OptionsAt("09:30"));
        DateOnly atDue = CollectionHealth.ExpectedSnapshotDate(Utc(2026, 10, 5, 0, 30), OptionsAt("09:30"));

        // Assert
        // 1초 전에는 어제, 정각부터는 오늘이어야 합니다.
        await Assert.That(before).IsEqualTo(new DateOnly(2026, 10, 4));
        await Assert.That(atDue).IsEqualTo(new DateOnly(2026, 10, 5));
    }
}
