using YoutubeStatKeeper.Core.Models;

namespace YoutubeStatKeeper.Service.Workers;

// WaitUntilUtc가 null이면 지금 실행한다.
public readonly record struct ScheduleDecision(DateTime? WaitUntilUtc, string Reason)
{
    public bool RunNow => WaitUntilUtc is null;
}

// 현재 시각과 오늘(KST) run 기록만으로 다음 행동을 정한다. 타이머·DB와 분리해 테스트한다.
public static class CollectionSchedule
{
    // 다른 프로세스의 run이 실행 중일 때 다시 확인하기까지의 간격
    internal static readonly TimeSpan RunningRecheckDelay = TimeSpan.FromMinutes(1);

    public static ScheduleDecision Decide(DateTime nowUtc, CollectionOptions options, IReadOnlyCollection<CollectionRun> todayRuns)
    {
        var todayKst = DateOnly.FromDateTime(KstDate.UtcToKst(nowUtc));
        var scheduledUtc = KstDate.KstToUtc(todayKst.ToDateTime(options.TimeKst));
        var nextScheduledUtc = scheduledUtc.AddDays(1);

        if (nowUtc < scheduledUtc)
            return new ScheduleDecision(scheduledUtc, "오늘 예정 시각 전");

        if (todayRuns.Any(r => r.Status == CollectionRunStatus.Succeeded))
            return new ScheduleDecision(nextScheduledUtc, "오늘 수집 완료");

        if (todayRuns.Any(r => r.Status == CollectionRunStatus.Running))
            return new ScheduleDecision(nowUtc + RunningRecheckDelay, "다른 수집 실행 중");

        if (todayRuns.Count(r => r.Trigger == CollectionRunTrigger.Scheduled) >= options.MaxRunsPerDay)
            return new ScheduleDecision(nextScheduledUtc, "오늘 자동 실행 횟수 소진");

        var lastFinishedUtc = todayRuns.Max(r => r.FinishedAt);
        if (lastFinishedUtc is { } finished && finished + options.RetryInterval > nowUtc)
        {
            var retryUtc = finished + options.RetryInterval;
            return retryUtc < nextScheduledUtc
                ? new ScheduleDecision(retryUtc, "실패 후 재시도 대기")
                : new ScheduleDecision(nextScheduledUtc, "실패 후 재시도 대기");
        }

        return new ScheduleDecision(null, "실행");
    }
}
