using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Service.Data;
using YoutubeStatKeeper.Service.Models;

namespace YoutubeStatKeeper.Service.Endpoints;

/// <summary>
/// 두 run 사이에 조회수가 많이 늘어난 영상의 순위 API입니다.
/// </summary>
public static class ViewGrowthEndpoints
{
    /// <summary>
    /// 요청에 days가 없을 때 비교할 날짜 수입니다.
    /// </summary>
    internal const int DefaultDays = 7;

    /// <summary>
    /// days의 상한입니다.
    /// </summary>
    internal const int MaxDays = 3650;

    /// <summary>
    /// 요청에 limit가 없을 때 조회할 영상 수입니다.
    /// </summary>
    internal const int DefaultLimit = 10;

    /// <summary>
    /// limit의 상한입니다.
    /// </summary>
    internal const int MaxLimit = 100;

    /// <summary>
    /// 조회수 증가 순위 엔드포인트를 연결합니다.
    /// </summary>
    /// <param name="app">웹 앱.</param>
    public static void MapViewGrowthEndpoints(this WebApplication app) =>
        app.MapGet("/view-growth", GetViewGrowthAsync)
            .WithTags(ApiDocs.RankingTag)
            .WithTitle("조회수 증가 순위")
            .WithParameter("days", note: $"기본값은 {DefaultDays}, 최댓값은 {MaxDays}입니다.")
            .WithLimit(DefaultLimit, MaxLimit);

    /// <summary>
    /// GET /view-growth 요청을 처리하며, 조회수가 늘어난 영상을 증가량 내림차순으로 반환합니다.
    /// </summary>
    /// <remarks>
    /// to 날짜까지의 마지막 수집과, 그 days일 전까지의 마지막 수집을 비교합니다.
    /// 수집이 빠졌으면 실제 비교 기간이 days와 다를 수 있으므로, 기간은 응답의 from과 to로 확인합니다.
    /// 최신 순위가 필요하면 to를 비워 두세요.
    /// </remarks>
    /// <param name="days">며칠 동안의 증가량인지. 범위를 벗어나면 가장 가까운 값으로 맞춥니다.</param>
    /// <param name="to">끝 날짜(KST, 포함). 없으면 마지막 성공 run이 시작한 날짜.</param>
    /// <param name="limit">조회할 영상 수. 범위를 벗어나면 가장 가까운 값으로 맞춥니다.</param>
    /// <param name="dbContext">DB 컨텍스트.</param>
    /// <param name="cancellationToken">요청 취소 토큰.</param>
    /// <returns>조회수 증가 순위. 비교할 run이 둘이 안 되면 빈 순위.</returns>
    internal static async Task<Ok<ViewGrowthResponse>> GetViewGrowthAsync(
        int? days, DateOnly? to, int? limit, AppDbContext dbContext, CancellationToken cancellationToken)
    {
        // 끝 날짜까지의 마지막 성공 run을 끝으로 삼습니다. 그때까지 성공한 run이 없으면 비교할 것이 없습니다.
        Run? toRun = await FindLastSucceededAsync(dbContext, to, cancellationToken);
        if (toRun is null)
            return TypedResults.Ok(new ViewGrowthResponse(null, null, 0, 0, []));

        // 끝 날짜의 days일 전까지의 마지막 성공 run을 시작으로 삼습니다. 그만큼 오래된 run이 없으면 첫 성공 run을 씁니다.
        DateOnly toDate = to ?? KstDate.DateOf(toRun.StartedAt);
        DateOnly fromDate = toDate.AddDays(-Math.Clamp(days ?? DefaultDays, 1, MaxDays));
        Run fromRun = await FindLastSucceededAsync(dbContext, fromDate, cancellationToken)
            ?? await dbContext.Runs
                .AsNoTracking()
                .Where(r => r.Status == RunStatus.Succeeded)
                .OrderBy(r => r.StartedAt)
                .ThenBy(r => r.Id)
                .FirstAsync(cancellationToken);

        // 시작과 끝이 같은 run이면 늘어난 양을 알 수 없습니다.
        RunPointResponse fromPoint = RunPointResponse.From(fromRun);
        RunPointResponse toPoint = RunPointResponse.From(toRun);
        if (fromRun.Id == toRun.Id)
            return TypedResults.Ok(new ViewGrowthResponse(fromPoint, toPoint, 0, 0, []));

        // 끝 run에 통계가 있는 영상마다 시작 run의 조회수를 붙입니다. 시작 run 뒤에 게시한 영상은 0에서 시작한 것으로 봅니다.
        IQueryable<VideoStatsHistory> stats = dbContext.VideoStatsHistories.AsNoTracking();
        IQueryable<VideoStatsHistory> toStats = stats.Where(s => s.RunId == toRun.Id);
        var compared = toStats
            .Join(dbContext.Videos.AsNoTracking(), s => s.VideoId, v => v.VideoId, (s, v) => new { Video = v, To = s.ViewCount })
            .LeftJoin(
                stats.Where(s => s.RunId == fromRun.Id),
                x => x.Video.VideoId,
                s => s.VideoId,
                (x, s) => new
                {
                    x.Video,
                    From = s!.ViewCount ?? (x.Video.Metadata.PublishedAt > fromRun.StartedAt ? 0L : null),
                    x.To,
                })
            .Where(x => x.From != null && x.To != null);

        // 비교할 수 있는 영상과 없는 영상을 셉니다.
        int total = await compared.CountAsync(cancellationToken);
        int excluded = await toStats.CountAsync(cancellationToken) - total;

        // 증가량이 큰 순서로, 같으면 영상 ID순으로 읽습니다.
        List<ViewGrowthItemResponse> items = await compared
            .OrderByDescending(x => x.To - x.From)
            .ThenBy(x => x.Video.VideoId)
            .Take(Math.Clamp(limit ?? DefaultLimit, 1, MaxLimit))
            .Select(x => new ViewGrowthItemResponse(
                x.Video.VideoId, x.Video.Metadata.Title, x.Video.Metadata.ChannelId, x.Video.Metadata.ChannelTitle,
                x.Video.Metadata.PublishedAt, x.Video.Metadata.DurationSeconds, x.Video.Metadata.PrivacyStatus,
                x.Video.Status, x.From!.Value, x.To!.Value, x.To!.Value - x.From!.Value))
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(new ViewGrowthResponse(fromPoint, toPoint, total, excluded, items));
    }

    /// <summary>
    /// 주어진 날짜까지 시작한 성공 run 가운데 마지막 run을 찾습니다.
    /// </summary>
    /// <param name="dbContext">DB 컨텍스트.</param>
    /// <param name="date">끝 날짜(KST, 포함). 없으면 모든 run에서 찾습니다.</param>
    /// <param name="cancellationToken">요청 취소 토큰.</param>
    /// <returns>마지막 성공 run. 없으면 null.</returns>
    private static Task<Run?> FindLastSucceededAsync(
        AppDbContext dbContext, DateOnly? date, CancellationToken cancellationToken) =>
        dbContext.Runs
            .AsNoTracking()
            .StartedWithin(from: null, to: date)
            .Where(r => r.Status == RunStatus.Succeeded)
            .OrderByDescending(r => r.StartedAt)
            .ThenByDescending(r => r.Id)
            .FirstOrDefaultAsync(cancellationToken);
}
