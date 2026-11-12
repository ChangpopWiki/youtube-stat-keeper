using YoutubeStatKeeper.Service.Models;

namespace YoutubeStatKeeper.Service.Scheduling;

/// <summary>
/// 수집 상태 판정 결과입니다.
/// </summary>
/// <param name="IsHealthy">True면 수집이 스케줄을 따라오고 있고, false면 뒤처졌습니다.</param>
/// <param name="Reason">판정 근거.</param>
/// <param name="ExpectedSnapshotDate">지금쯤 성공했어야 하는 스냅숏 날짜(KST).</param>
public readonly record struct HealthEvaluation(bool IsHealthy, string Reason, DateOnly ExpectedSnapshotDate);

/// <summary>
/// 마지막 성공 run이 스케줄상 기대되는 날짜를 따라오고 있는지 판정하는 도우미입니다.
/// 기대 날짜와 재시도 기회는 <see cref="RunSchedule"/>의 규칙으로 구합니다.
/// 시계·DB와 분리해 테스트합니다.
/// </summary>
public static class RunHealth
{
    /// <summary>
    /// 지금쯤 수집이 성공해 있어야 하는 스냅숏 날짜를 구합니다.
    /// </summary>
    /// <param name="nowUtc">현재 UTC 시각.</param>
    /// <param name="options">수집 설정.</param>
    /// <returns>가장 최근에 지난 예정 시각의 KST 날짜.</returns>
    public static DateOnly ExpectedSnapshotDate(DateTime nowUtc, CollectionOptions options) =>
        KstDate.DateOf(RunSchedule.LastScheduledUtc(nowUtc, options));

    /// <summary>
    /// 현재 시각과 run 기록으로 수집 상태를 판정합니다.
    /// </summary>
    /// <param name="nowUtc">현재 UTC 시각.</param>
    /// <param name="options">수집 설정.</param>
    /// <param name="lastSucceeded">마지막으로 성공한 run. 없으면 null.</param>
    /// <param name="expectedDateRuns">기대 날짜(<see cref="ExpectedSnapshotDate"/>)의 run. 그 밖의 run이 섞여 있어도 무시합니다.</param>
    /// <returns>판정 결과.</returns>
    public static HealthEvaluation Evaluate(
        DateTime nowUtc,
        CollectionOptions options,
        Run? lastSucceeded,
        IReadOnlyCollection<Run> expectedDateRuns)
    {
        // 가장 최근에 지난 예정 시각과 그 KST 날짜를 구합니다.
        DateTime lastScheduledUtc = RunSchedule.LastScheduledUtc(nowUtc, options);
        DateOnly expectedDate = KstDate.DateOf(lastScheduledUtc);

        // 성공한 적이 없으면 비정상입니다.
        if (lastSucceeded is null)
            return new HealthEvaluation(IsHealthy: false, "성공한 수집이 없습니다", expectedDate);

        // 기대 날짜까지 성공했으면 정상입니다.
        if (lastSucceeded.SnapshotDate >= expectedDate)
            return new HealthEvaluation(IsHealthy: true, "최신 수집 완료", expectedDate);

        // 기대 날짜의 수집이 성공할 기회가 남아 있는 동안은 전날 성공까지 정상으로 봅니다(예정 시각 직후에는 수집·재시도가 진행 중일 수 있으므로).
        // 재시도 기간은 스케줄러가 멈춘 경우에도 끝내 비정상으로 바뀌게 하는 상한입니다.
        bool isWithinRetryWindow = nowUtc < lastScheduledUtc + RunSchedule.RetryWindow(options);
        bool hasAttemptLeft = RunSchedule.HasAttemptLeft(nowUtc, options, expectedDate, expectedDateRuns);
        if (isWithinRetryWindow && hasAttemptLeft && lastSucceeded.SnapshotDate >= expectedDate.AddDays(-1))
            return new HealthEvaluation(IsHealthy: true, "오늘 수집 진행 중", expectedDate);

        // 기대 날짜의 성공이 없고, 성공할 기회가 남지 않았거나 전날 성공도 없으므로 비정상입니다.
        return new HealthEvaluation(IsHealthy: false, $"{expectedDate:yyyy-MM-dd} 수집이 아직 성공하지 않았습니다", expectedDate);
    }
}
