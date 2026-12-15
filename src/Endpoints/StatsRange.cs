using YoutubeStatKeeper.Service.Models;

namespace YoutubeStatKeeper.Service.Endpoints;

/// <summary>
/// 통계 이력 조회의 KST 날짜 범위를 run 시작 시각 조건으로 바꾸는 도우미입니다.
/// </summary>
internal static class StatsRange
{
    /// <summary>
    /// 시작 시각이 KST 날짜 범위 안인 run만 남깁니다.
    /// </summary>
    /// <param name="runs">거를 run.</param>
    /// <param name="from">시작 날짜(KST, 포함). 없으면 처음부터.</param>
    /// <param name="to">끝 날짜(KST, 포함). 없으면 끝까지.</param>
    /// <returns>범위 안에 시작한 run.</returns>
    public static IQueryable<Run> StartedWithin(this IQueryable<Run> runs, DateOnly? from, DateOnly? to)
    {
        // 시작 날짜가 있으면 그날 KST 자정부터 남깁니다. 가장 이른 날짜는 범위를 좁히지 않고 UTC로 바꿀 수도 없어 건너뜁니다.
        if (from is { } fromDate && fromDate > DateOnly.MinValue)
        {
            DateTime fromUtc = KstDate.StartUtcOf(fromDate);
            runs = runs.Where(r => r.StartedAt >= fromUtc);
        }

        // 끝 날짜가 있으면 다음 날 KST 자정 전까지 남깁니다. 가장 늦은 날짜는 범위를 좁히지 않고 다음 날도 없어 건너뜁니다.
        if (to is { } toDate && toDate < DateOnly.MaxValue)
        {
            DateTime toUtc = KstDate.StartUtcOf(toDate.AddDays(1));
            runs = runs.Where(r => r.StartedAt < toUtc);
        }

        return runs;
    }
}
