using YoutubeStatKeeper.Core.Models;

namespace YoutubeStatKeeper.Service.Workers;

public readonly record struct HealthEvaluation(bool Healthy, string Reason, DateOnly ExpectedSnapshotDate);

// 마지막 성공 run이 스케줄상 기대되는 날짜를 따라오고 있는지 판정한다. 시계·DB와 분리해 테스트한다.
public static class CollectionHealth
{
    public static HealthEvaluation Evaluate(DateTime nowUtc, CollectionOptions options, CollectionRun? lastSucceeded)
    {
        // 가장 최근에 지난 예정 시각과 그 KST 날짜
        var todayKst = DateOnly.FromDateTime(KstDate.UtcToKst(nowUtc));
        var scheduledTodayUtc = KstDate.KstToUtc(todayKst.ToDateTime(options.TimeKst));
        var dueUtc = nowUtc >= scheduledTodayUtc ? scheduledTodayUtc : scheduledTodayUtc.AddDays(-1);
        var dueDate = DateOnly.FromDateTime(KstDate.UtcToKst(dueUtc));

        if (lastSucceeded is null)
            return new HealthEvaluation(false, "성공한 수집이 없습니다", dueDate);

        if (lastSucceeded.SnapshotDate >= dueDate)
            return new HealthEvaluation(true, "최신 수집 완료", dueDate);

        // 예정 시각 직후에는 수집·재시도가 진행 중일 수 있으므로, 재시도 기회가 남아 있는 동안은 전날 성공까지 허용한다.
        var retryWindow = options.RetryInterval * options.MaxRunsPerDay;
        if (nowUtc < dueUtc + retryWindow && lastSucceeded.SnapshotDate >= dueDate.AddDays(-1))
            return new HealthEvaluation(true, "오늘 수집 진행 중", dueDate);

        return new HealthEvaluation(false, $"{dueDate:yyyy-MM-dd} 수집이 아직 성공하지 않았습니다", dueDate);
    }
}
