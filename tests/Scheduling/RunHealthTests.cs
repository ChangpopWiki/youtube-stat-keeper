using YoutubeStatKeeper.Service;
using YoutubeStatKeeper.Service.Models;
using YoutubeStatKeeper.Service.Scheduling;

namespace YoutubeStatKeeper.Tests.Scheduling;

/// <summary>
/// <see cref="RunHealth"/>의 수집 상태 판정을 검증하는 테스트입니다.
/// 기본 설정은 매일 00:00 KST가 예정 시각이고, 재시도 기간은 RetryInterval 1시간 × 4회 = 4시간입니다.
/// </summary>
public class RunHealthTests
{
    // 기본 설정에서 2026-10-05 KST의 예정 시각(00:00 KST)과 그 직전 예정 시각
    private static readonly DateTime Scheduled = new(2026, 10, 4, 15, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime PreviousScheduled = Scheduled.AddDays(-1);

    // 기본 수집 설정
    private static readonly CollectionOptions Defaults = new();

    /// <summary>
    /// 주어진 시각에 시작한 성공 run을 만듭니다.
    /// </summary>
    /// <param name="startedAt">시작한 UTC 시각.</param>
    /// <returns>성공 run.</returns>
    private static Run SucceededRun(DateTime startedAt) => new()
    {
        Trigger = RunTrigger.Scheduled,
        Status = RunStatus.Succeeded,
        StartedAt = startedAt,
        FinishedAt = startedAt.AddMinutes(1),
    };

    /// <summary>
    /// 예정 시각 뒤에 시작한 자동 실행 run을 만듭니다.
    /// </summary>
    /// <param name="status">run의 상태.</param>
    /// <returns>자동 실행 run.</returns>
    private static Run ScheduledRun(RunStatus status) => new()
    {
        Trigger = RunTrigger.Scheduled,
        Status = status,
        StartedAt = Scheduled.AddMinutes(1),
    };

    /// <summary>
    /// 자동 실행 실패 4회(기본 횟수를 모두 쓴 상태)를 만듭니다.
    /// </summary>
    /// <returns>실패 run 목록.</returns>
    private static List<Run> FailedFourTimes() =>
        Enumerable.Range(0, 4).Select(_ => ScheduledRun(RunStatus.Failed)).ToList();

    /// <summary>
    /// 성공한 run이 없으면 비정상이고 기대 예정 시각을 알려 주는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Evaluate_NoRun_UnhealthyWithExpectedScheduledAt()
    {
        // Act
        // 예정 시각 9시간 뒤에 판정합니다.
        HealthEvaluation evaluation = RunHealth.Evaluate(Scheduled.AddHours(9), Defaults, null, []);

        // Assert
        // 비정상이고 기대 예정 시각은 그 예정 시각이어야 합니다.
        await Assert.That(evaluation.IsHealthy).IsFalse();
        await Assert.That(evaluation.ExpectedScheduledAt).IsEqualTo(Scheduled);
    }

    /// <summary>
    /// 가장 최근 예정 시각 뒤에 시작해 성공했으면 정상인지 확인합니다.
    /// </summary>
    /// <param name="minutesAfterScheduled">예정 시각에서 시작까지의 분.</param>
    [Test]
    [Arguments(0)]
    [Arguments(30)]
    public async Task Evaluate_SucceededSinceSchedule_Healthy(int minutesAfterScheduled)
    {
        // Act
        // 예정 시각이나 그 뒤에 시작한 성공 run으로 판정합니다.
        HealthEvaluation evaluation = RunHealth.Evaluate(
            Scheduled.AddHours(9), Defaults, SucceededRun(Scheduled.AddMinutes(minutesAfterScheduled)), []);

        // Assert
        // 정상이고 최신 수집 완료여야 합니다.
        await Assert.That(evaluation.IsHealthy).IsTrue();
        await Assert.That(evaluation.Reason).IsEqualTo("최신 수집 완료");
    }

    /// <summary>
    /// 재시도 기간 안이면 직전 예정분의 성공으로 정상인지 확인합니다.
    /// </summary>
    [Test]
    public async Task Evaluate_PreviousScheduleSuccessWithinWindow_Healthy()
    {
        // Act
        // 예정 시각 1시간 뒤, 직전 예정분의 성공으로 판정합니다.
        HealthEvaluation evaluation = RunHealth.Evaluate(
            Scheduled.AddHours(1), Defaults, SucceededRun(PreviousScheduled.AddMinutes(1)), []);

        // Assert
        // 정상이고 진행 중이어야 합니다.
        await Assert.That(evaluation.IsHealthy).IsTrue();
        await Assert.That(evaluation.Reason).IsEqualTo("이번 예정분 수집 진행 중");
    }

    /// <summary>
    /// 예정 시각 전에 시작한 수동 성공은 이번 예정분으로 치지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Evaluate_SuccessJustBeforeSchedule_CountsAsPreviousSchedule()
    {
        // Act
        // 예정 시각 1초 전에 시작한 성공 run으로, 재시도 기간 안과 끝에 판정합니다.
        Run succeeded = SucceededRun(Scheduled.AddSeconds(-1));
        HealthEvaluation inside = RunHealth.Evaluate(Scheduled.AddHours(1), Defaults, succeeded, []);
        HealthEvaluation atEnd = RunHealth.Evaluate(Scheduled.AddHours(4), Defaults, succeeded, []);

        // Assert
        // 안에서는 진행 중으로 정상, 끝에서는 비정상이어야 합니다.
        await Assert.That(inside.Reason).IsEqualTo("이번 예정분 수집 진행 중");
        await Assert.That(atEnd.IsHealthy).IsFalse();
    }

    /// <summary>
    /// 재시도 기간 경계에서 판정이 바뀌는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Evaluate_RetryWindowBoundary_HealthyInsideAndUnhealthyAtEnd()
    {
        // Arrange
        // 직전 예정분의 성공 run을 준비합니다.
        Run succeeded = SucceededRun(PreviousScheduled);

        // Act
        // 재시도 기간 1초 전과 끝에 판정합니다.
        HealthEvaluation inside = RunHealth.Evaluate(Scheduled.AddHours(4).AddSeconds(-1), Defaults, succeeded, []);
        HealthEvaluation atEnd = RunHealth.Evaluate(Scheduled.AddHours(4), Defaults, succeeded, []);

        // Assert
        // 1초 전에는 정상, 끝에서는 비정상이어야 합니다.
        await Assert.That(inside.IsHealthy).IsTrue();
        await Assert.That(atEnd.IsHealthy).IsFalse();
    }

    /// <summary>
    /// 재시도 기간이 설정을 따르는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Evaluate_CustomRetryOptions_WindowFollowsOptions()
    {
        // Arrange
        // 30분 간격 2회(재시도 기간 1시간) 설정과 직전 예정분의 성공 run을 준비합니다.
        var options = new CollectionOptions { RetryInterval = TimeSpan.FromMinutes(30), MaxRunsPerSchedule = 2 };
        Run succeeded = SucceededRun(PreviousScheduled);

        // Act
        // 재시도 기간 1초 전과 끝에 판정합니다.
        HealthEvaluation inside = RunHealth.Evaluate(Scheduled.AddHours(1).AddSeconds(-1), options, succeeded, []);
        HealthEvaluation atEnd = RunHealth.Evaluate(Scheduled.AddHours(1), options, succeeded, []);

        // Assert
        // 1초 전에는 정상, 끝에서는 비정상이어야 합니다.
        await Assert.That(inside.IsHealthy).IsTrue();
        await Assert.That(atEnd.IsHealthy).IsFalse();
    }

    /// <summary>
    /// 직전 예정분보다 오래된 성공은 재시도 기간 안이어도 비정상인지 확인합니다.
    /// </summary>
    [Test]
    public async Task Evaluate_SuccessBeforePreviousSchedule_Unhealthy()
    {
        // Act
        // 직전 예정 시각 1초 전에 시작한 성공 run으로 판정합니다.
        HealthEvaluation evaluation = RunHealth.Evaluate(
            Scheduled.AddHours(1), Defaults, SucceededRun(PreviousScheduled.AddSeconds(-1)), []);

        // Assert
        // 비정상이고 사유에 이번 예정 시각(KST)이 들어 있어야 합니다.
        await Assert.That(evaluation.IsHealthy).IsFalse();
        await Assert.That(evaluation.Reason).Contains("2026-10-05 00:00(KST)");
    }

    /// <summary>
    /// 재시도 기간 안이어도 자동 실행 횟수를 다 썼으면 비정상인지 확인합니다.
    /// </summary>
    [Test]
    public async Task Evaluate_AttemptsExhaustedDuringWindow_Unhealthy()
    {
        // Act
        // 자동 실행 실패 4회 뒤, 재시도 기간 안에서 판정합니다.
        HealthEvaluation evaluation = RunHealth.Evaluate(
            Scheduled.AddHours(3), Defaults, SucceededRun(PreviousScheduled), FailedFourTimes());

        // Assert
        // 비정상이어야 합니다.
        await Assert.That(evaluation.IsHealthy).IsFalse();
    }

    /// <summary>
    /// 마지막 시도가 실행 중이면 횟수를 다 썼어도 재시도 기간 안에서는 정상인지 확인합니다.
    /// </summary>
    [Test]
    public async Task Evaluate_LastAttemptStillRunningDuringWindow_Healthy()
    {
        // Arrange
        // 실패 4회와 실행 중인 run을 준비합니다.
        List<Run> runs = FailedFourTimes().Append(ScheduledRun(RunStatus.Running)).ToList();

        // Act
        // 재시도 기간 안에서 판정합니다.
        HealthEvaluation evaluation = RunHealth.Evaluate(
            Scheduled.AddHours(3), Defaults, SucceededRun(PreviousScheduled), runs);

        // Assert
        // 정상이어야 합니다.
        await Assert.That(evaluation.IsHealthy).IsTrue();
    }

    /// <summary>
    /// 재시도 기간이 지나면 run이 실행 중이어도 비정상인지 확인합니다.
    /// </summary>
    [Test]
    public async Task Evaluate_RunStillRunningAfterWindow_Unhealthy()
    {
        // Act
        // 실행 중인 run이 있는 채로 재시도 기간 뒤에 판정합니다.
        HealthEvaluation evaluation = RunHealth.Evaluate(
            Scheduled.AddHours(5), Defaults, SucceededRun(PreviousScheduled), [ScheduledRun(RunStatus.Running)]);

        // Assert
        // 비정상이어야 합니다.
        await Assert.That(evaluation.IsHealthy).IsFalse();
    }

    /// <summary>
    /// 짧은 간격에서도 직전 예정분까지만 정상으로 보는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Evaluate_ShortInterval_AllowsOnlyPreviousSchedule()
    {
        // Arrange
        // 2시간 간격, 30분 재시도 간격 설정을 준비합니다.
        var options = new CollectionOptions { Interval = TimeSpan.FromHours(2), RetryInterval = TimeSpan.FromMinutes(30) };
        DateTime now = Scheduled.AddHours(1);

        // Act
        // 직전 예정분(2시간 전)의 성공과 그보다 앞선 성공으로 판정합니다.
        HealthEvaluation previous = RunHealth.Evaluate(now, options, SucceededRun(Scheduled.AddHours(-2)), []);
        HealthEvaluation older = RunHealth.Evaluate(now, options, SucceededRun(Scheduled.AddHours(-2).AddSeconds(-1)), []);

        // Assert
        // 직전 예정분은 정상, 그보다 앞선 성공은 비정상이어야 합니다.
        await Assert.That(previous.IsHealthy).IsTrue();
        await Assert.That(previous.ExpectedScheduledAt).IsEqualTo(Scheduled);
        await Assert.That(older.IsHealthy).IsFalse();
    }
}
