using YoutubeStatKeeper.Core.Models;

namespace YoutubeStatKeeper.Service.Workers;

/// <summary>
/// 스케줄러가 다음에 할 행동입니다.
/// </summary>
/// <param name="WaitUntilUtc">다시 판단할 UTC 시각. null이면 지금 실행합니다.</param>
/// <param name="Reason">판단 근거.</param>
public readonly record struct ScheduleDecision(DateTime? WaitUntilUtc, string Reason)
{
    /// <summary>
    /// 지금 수집을 실행해야 하는지를 가져옵니다.
    /// </summary>
    public bool IsDueNow => WaitUntilUtc is null;
}

/// <summary>
/// 현재 시각과 오늘(KST) run 기록만으로 다음 행동을 정하는 도우미입니다.
/// 타이머·DB와 분리해 테스트합니다.
/// </summary>
public static class CollectionSchedule
{
    /// <summary>
    /// 다른 프로세스의 run이 실행 중일 때 다시 확인하기까지의 간격입니다.
    /// </summary>
    internal static readonly TimeSpan RunningRecheckDelay = TimeSpan.FromMinutes(1);

    /// <summary>
    /// 지금 수집을 실행할지, 언제까지 기다릴지 정합니다.
    /// </summary>
    /// <param name="nowUtc">현재 UTC 시각.</param>
    /// <param name="options">수집 설정.</param>
    /// <param name="todayRuns">스냅숏 날짜가 오늘(KST)인 run.</param>
    /// <returns>다음 행동.</returns>
    public static ScheduleDecision Decide(DateTime nowUtc, CollectionOptions options, IReadOnlyCollection<CollectionRun> todayRuns)
    {
        // 오늘과 내일의 예정 시각을 구합니다.
        DateOnly todayKst = KstDate.DateOf(nowUtc);
        DateTime scheduledUtc = KstDate.KstToUtc(todayKst.ToDateTime(options.TimeKst));
        DateTime nextScheduledUtc = scheduledUtc.AddDays(1);

        // 예정 시각 전이면 그때까지 기다립니다.
        if (nowUtc < scheduledUtc)
            return new ScheduleDecision(scheduledUtc, "오늘 예정 시각 전");

        // 오늘 이미 성공했으면 내일까지 기다립니다.
        if (todayRuns.Any(r => r.Status == CollectionRunStatus.Succeeded))
            return new ScheduleDecision(nextScheduledUtc, "오늘 수집 완료");

        // 다른 run이 실행 중이면 잠시 뒤 다시 확인합니다.
        if (todayRuns.Any(r => r.Status == CollectionRunStatus.Running))
            return new ScheduleDecision(nowUtc + RunningRecheckDelay, "다른 수집 실행 중");

        // 자동 실행 횟수를 다 썼으면 내일까지 기다립니다.
        if (todayRuns.Count(r => r.Trigger == CollectionRunTrigger.Scheduled) >= options.MaxRunsPerDay)
            return new ScheduleDecision(nextScheduledUtc, "오늘 자동 실행 횟수 소진");

        // 재시도 간격이 아직 지나지 않았으면 그때까지(내일 예정 시각을 넘지 않게) 기다립니다.
        DateTime? lastFinishedUtc = todayRuns.Max(r => r.FinishedAt);
        if (lastFinishedUtc is { } finished && finished + options.RetryInterval > nowUtc)
        {
            DateTime retryUtc = finished + options.RetryInterval;
            return new ScheduleDecision(retryUtc < nextScheduledUtc ? retryUtc : nextScheduledUtc, "실패 후 재시도 대기");
        }

        // 기다릴 이유를 하나도 찾지 못했으므로 지금 실행합니다.
        return new ScheduleDecision(null, "실행");
    }
}
