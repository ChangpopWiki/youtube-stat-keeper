using YoutubeStatKeeper.Service.Models;

namespace YoutubeStatKeeper.Service.Scheduling;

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
/// 자동 수집의 예정 시각과 재시도 규칙을 한 곳에 모은 도우미입니다.
/// 예정 시각은 기준 시각(<see cref="CollectionOptions.TimeKst"/>)부터 <see cref="CollectionOptions.Interval"/>마다 돌아오며,
/// 예정 시각 T의 몫(예정분)은 T 이후에 시작해 성공한 run이 있으면 채워집니다.
/// 스케줄러의 다음 행동과 상태 점검이 기대하는 예정 시각·재시도 기회를 같은 규칙으로 계산합니다.
/// 타이머·DB와 분리해 테스트합니다.
/// </summary>
public static class RunSchedule
{
    /// <summary>
    /// 다른 run이 실행 중일 때 다시 확인하기까지의 간격입니다.
    /// </summary>
    internal static readonly TimeSpan RunningRecheckDelay = TimeSpan.FromMinutes(1);

    /// <summary>
    /// 예정 시각을 세기 시작하는 KST 날짜입니다. 이날의 기준 시각부터 간격마다 예정 시각이 돌아옵니다.
    /// 간격이 24시간을 나누어떨어지게 하면 어느 날이든 같은 시각들이 되므로, 이 날짜는 그렇지 않은 간격에서만 결과를 바꿉니다.
    /// </summary>
    private static readonly DateOnly AnchorDateKst = new(2026, 1, 1);

    /// <summary>
    /// 지금 수집을 실행할지, 언제까지 기다릴지 정합니다.
    /// </summary>
    /// <param name="nowUtc">현재 UTC 시각.</param>
    /// <param name="options">수집 설정.</param>
    /// <param name="runs">
    /// 가장 최근에 지난 예정 시각(<see cref="LastScheduledUtc"/>) 이후에 시작한 run과, 시작 시각과 무관하게 실행 중인 run.
    /// 그 밖의 run이 섞여 있어도 무시합니다.
    /// </param>
    /// <returns>다음 행동.</returns>
    public static ScheduleDecision Decide(DateTime nowUtc, CollectionOptions options, IReadOnlyCollection<Run> runs)
    {
        // 가장 최근에 지난 예정 시각과 다음 예정 시각을 구하고, 그 예정분의 run을 고릅니다.
        DateTime scheduledUtc = LastScheduledUtc(nowUtc, options);
        DateTime nextScheduledUtc = scheduledUtc + options.Interval;
        List<Run> scheduledRuns = RunsStartedSince(scheduledUtc, runs);

        // 이번 예정분을 이미 채웠으면 다음 예정 시각까지 기다립니다.
        if (scheduledRuns.Any(r => r.Status == RunStatus.Succeeded))
            return new ScheduleDecision(nextScheduledUtc, "이번 예정분 수집 완료");

        // 어느 run이든 실행 중이면 잠시 뒤 다시 확인합니다(실행 중인 run은 하나만 허용되어 새 run을 시작할 수 없으므로).
        if (runs.Any(r => r.Status == RunStatus.Running))
            return new ScheduleDecision(nowUtc + RunningRecheckDelay, "다른 수집 실행 중");

        // 이번 예정분의 자동 실행 횟수를 다 썼으면 다음 예정 시각까지 기다립니다.
        if (ScheduledRunCount(scheduledRuns) >= options.MaxRunsPerSchedule)
            return new ScheduleDecision(nextScheduledUtc, "이번 예정분 자동 실행 횟수 소진");

        // 재시도 간격이 아직 지나지 않았으면 그때까지(다음 예정 시각을 넘지 않게) 기다립니다.
        DateTime? lastFinishedUtc = scheduledRuns.Max(r => r.FinishedAt);
        if (lastFinishedUtc is { } finished && finished + options.RetryInterval > nowUtc)
        {
            DateTime retryUtc = finished + options.RetryInterval;
            return new ScheduleDecision(retryUtc < nextScheduledUtc ? retryUtc : nextScheduledUtc, "실패 후 재시도 대기");
        }

        // 기다릴 이유를 하나도 찾지 못했으므로 지금 실행합니다.
        return new ScheduleDecision(null, "실행");
    }

    /// <summary>
    /// 가장 최근에 지난 예정 시각을 구합니다. 지금쯤이면 이 예정분의 수집이 성공해 있어야 합니다.
    /// </summary>
    /// <param name="nowUtc">현재 UTC 시각.</param>
    /// <param name="options">수집 설정.</param>
    /// <returns>지금이거나 지금보다 앞선, 가장 가까운 예정 UTC 시각.</returns>
    public static DateTime LastScheduledUtc(DateTime nowUtc, CollectionOptions options)
    {
        // 기준 시각부터 지금까지 간격이 몇 번 지났는지 내림으로 셉니다(기준 시각 전이면 음수).
        DateTime anchorUtc = KstDate.KstToUtc(AnchorDateKst.ToDateTime(options.TimeKst));
        long intervalTicks = options.Interval.Ticks;
        long elapsedTicks = (nowUtc - anchorUtc).Ticks;
        long count = elapsedTicks / intervalTicks;
        if (elapsedTicks % intervalTicks < 0)
            count--;

        return anchorUtc.AddTicks(count * intervalTicks);
    }

    /// <summary>
    /// 예정 시각 뒤로 그 예정분의 자동 실행이 모두 끝나기를 기다려 줄 기간을 구합니다.
    /// 시도 사이의 간격은 자동 실행 횟수보다 하나 적지만, 각 run이 걸리는 시간을 감안해 간격 한 번만큼 여유를 더합니다.
    /// </summary>
    /// <param name="options">수집 설정.</param>
    /// <returns>예정 시각부터 잰 재시도 기간.</returns>
    public static TimeSpan RetryWindow(CollectionOptions options) => options.RetryInterval * options.MaxRunsPerSchedule;

    /// <summary>
    /// 주어진 예정분의 수집이 아직 성공할 기회가 남았는지 확인합니다.
    /// </summary>
    /// <param name="nowUtc">현재 UTC 시각.</param>
    /// <param name="options">수집 설정.</param>
    /// <param name="scheduledUtc">확인할 예정 시각.</param>
    /// <param name="runs">그 예정 시각 이후에 시작한 run. 그 밖의 run이 섞여 있어도 무시합니다.</param>
    /// <returns>그 예정분의 run이 실행 중이거나 스케줄러가 더 시도할 수 있으면 true, 아니면 false.</returns>
    public static bool HasAttemptLeft(
        DateTime nowUtc, CollectionOptions options, DateTime scheduledUtc, IReadOnlyCollection<Run> runs)
    {
        // 그 예정분의 run이 실행 중이면 결과를 기다릴 수 있습니다.
        List<Run> scheduledRuns = RunsStartedSince(scheduledUtc, runs);
        if (scheduledRuns.Any(r => r.Status == RunStatus.Running))
            return true;

        // 다음 예정 시각이 지났으면 더 시도하지 않습니다(그 뒤의 run은 다음 예정분으로 세므로).
        if (nowUtc >= scheduledUtc + options.Interval)
            return false;

        // 실행 중인 run이 없고 다음 예정 시각도 오지 않았으므로, 자동 실행 횟수가 남았는지로 정합니다.
        return ScheduledRunCount(scheduledRuns) < options.MaxRunsPerSchedule;
    }

    /// <summary>
    /// 예정 시각 이후에 시작한 run만 고릅니다.
    /// </summary>
    /// <param name="scheduledUtc">예정 시각.</param>
    /// <param name="runs">고를 run.</param>
    /// <returns>예정 시각이거나 그 뒤에 시작한 run.</returns>
    private static List<Run> RunsStartedSince(DateTime scheduledUtc, IEnumerable<Run> runs) =>
        runs.Where(r => r.StartedAt >= scheduledUtc).ToList();

    /// <summary>
    /// 자동 실행 횟수 제한에 드는 run을 셉니다. 수동 실행은 세지 않습니다.
    /// </summary>
    /// <param name="scheduledRuns">같은 예정분의 run.</param>
    /// <returns>스케줄러가 시작한 run 수.</returns>
    private static int ScheduledRunCount(IEnumerable<Run> scheduledRuns) =>
        scheduledRuns.Count(r => r.Trigger == RunTrigger.Scheduled);
}
