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
/// 일일 수집의 예정 시각과 재시도 규칙을 한 곳에 모은 도우미입니다.
/// 스케줄러의 다음 행동과 상태 점검이 기대하는 날짜·재시도 기회를 같은 규칙으로 계산합니다.
/// 타이머·DB와 분리해 테스트합니다.
/// </summary>
public static class CollectionSchedule
{
    /// <summary>
    /// 다른 run이 실행 중일 때 다시 확인하기까지의 간격입니다.
    /// </summary>
    internal static readonly TimeSpan RunningRecheckDelay = TimeSpan.FromMinutes(1);

    /// <summary>
    /// 지금 수집을 실행할지, 언제까지 기다릴지 정합니다.
    /// </summary>
    /// <param name="nowUtc">현재 UTC 시각.</param>
    /// <param name="options">수집 설정.</param>
    /// <param name="runs">스냅숏 날짜가 오늘(KST)인 run과, 날짜와 무관하게 실행 중인 run. 그 밖의 run이 섞여 있어도 무시합니다.</param>
    /// <returns>다음 행동.</returns>
    public static ScheduleDecision Decide(DateTime nowUtc, CollectionOptions options, IReadOnlyCollection<CollectionRun> runs)
    {
        // 오늘과 내일의 예정 시각을 구하고, 오늘 run을 고릅니다.
        DateOnly todayKst = KstDate.DateOf(nowUtc);
        DateTime scheduledUtc = ScheduledUtcOn(todayKst, options);
        DateTime nextScheduledUtc = scheduledUtc.AddDays(1);
        List<CollectionRun> todayRuns = runs.Where(r => r.SnapshotDate == todayKst).ToList();

        // 예정 시각 전이면 그때까지 기다립니다.
        if (nowUtc < scheduledUtc)
            return new ScheduleDecision(scheduledUtc, "오늘 예정 시각 전");

        // 오늘 이미 성공했으면 내일까지 기다립니다.
        if (todayRuns.Any(r => r.Status == CollectionRunStatus.Succeeded))
            return new ScheduleDecision(nextScheduledUtc, "오늘 수집 완료");

        // 어느 날짜의 run이든 실행 중이면 잠시 뒤 다시 확인합니다(실행 중인 run은 하나만 허용되어 새 run을 시작할 수 없으므로).
        if (runs.Any(r => r.Status == CollectionRunStatus.Running))
            return new ScheduleDecision(nowUtc + RunningRecheckDelay, "다른 수집 실행 중");

        // 자동 실행 횟수를 다 썼으면 내일까지 기다립니다.
        if (ScheduledRunCount(todayRuns) >= options.MaxRunsPerDay)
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

    /// <summary>
    /// 가장 최근에 지난 예정 시각을 구합니다. 그 시각의 KST 날짜가 지금쯤 수집이 성공해 있어야 하는 스냅숏 날짜입니다.
    /// </summary>
    /// <param name="nowUtc">현재 UTC 시각.</param>
    /// <param name="options">수집 설정.</param>
    /// <returns>지금이거나 지금보다 앞선, 가장 가까운 예정 UTC 시각.</returns>
    public static DateTime LastDueUtc(DateTime nowUtc, CollectionOptions options)
    {
        DateTime scheduledTodayUtc = ScheduledUtcOn(KstDate.DateOf(nowUtc), options);
        return nowUtc >= scheduledTodayUtc ? scheduledTodayUtc : scheduledTodayUtc.AddDays(-1);
    }

    /// <summary>
    /// 예정 시각 뒤로 그날의 자동 실행이 모두 끝나기를 기다려 줄 기간을 구합니다.
    /// 시도 사이의 간격은 자동 실행 횟수보다 하나 적지만, 각 run이 걸리는 시간을 감안해 간격 한 번만큼 여유를 더합니다.
    /// </summary>
    /// <param name="options">수집 설정.</param>
    /// <returns>예정 시각부터 잰 재시도 기간.</returns>
    public static TimeSpan RetryWindow(CollectionOptions options) => options.RetryInterval * options.MaxRunsPerDay;

    /// <summary>
    /// 주어진 스냅숏 날짜의 수집이 아직 성공할 기회가 남았는지 확인합니다.
    /// </summary>
    /// <param name="nowUtc">현재 UTC 시각.</param>
    /// <param name="options">수집 설정.</param>
    /// <param name="snapshotDate">확인할 스냅숏 날짜(KST).</param>
    /// <param name="runs">그 날짜의 run. 그 밖의 run이 섞여 있어도 무시합니다.</param>
    /// <returns>그 날짜의 run이 실행 중이거나 스케줄러가 더 시도할 수 있으면 true, 아니면 false.</returns>
    public static bool HasAttemptLeft(
        DateTime nowUtc, CollectionOptions options, DateOnly snapshotDate, IReadOnlyCollection<CollectionRun> runs)
    {
        // 그 날짜의 run이 실행 중이면 결과를 기다릴 수 있습니다.
        List<CollectionRun> dateRuns = runs.Where(r => r.SnapshotDate == snapshotDate).ToList();
        if (dateRuns.Any(r => r.Status == CollectionRunStatus.Running))
            return true;

        // 날짜가 이미 지났으면 더 시도하지 않습니다(새 run은 시작한 날의 날짜로 기록되므로).
        if (snapshotDate != KstDate.DateOf(nowUtc))
            return false;

        // 실행 중인 run이 없고 날짜도 지나지 않았으므로, 자동 실행 횟수가 남았는지로 정합니다.
        return ScheduledRunCount(dateRuns) < options.MaxRunsPerDay;
    }

    /// <summary>
    /// 주어진 KST 날짜의 예정 시각을 UTC로 구합니다.
    /// </summary>
    /// <param name="kstDate">KST 날짜.</param>
    /// <param name="options">수집 설정.</param>
    /// <returns>그 날짜의 예정 UTC 시각.</returns>
    private static DateTime ScheduledUtcOn(DateOnly kstDate, CollectionOptions options) =>
        KstDate.KstToUtc(kstDate.ToDateTime(options.TimeKst));

    /// <summary>
    /// 하루 자동 실행 횟수 제한에 드는 run을 셉니다. 수동 실행은 세지 않습니다.
    /// </summary>
    /// <param name="dateRuns">같은 스냅숏 날짜의 run.</param>
    /// <returns>스케줄러가 시작한 run 수.</returns>
    private static int ScheduledRunCount(IEnumerable<CollectionRun> dateRuns) =>
        dateRuns.Count(r => r.Trigger == CollectionRunTrigger.Scheduled);
}
