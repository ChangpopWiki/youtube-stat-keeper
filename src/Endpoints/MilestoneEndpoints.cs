using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Service.Data;
using YoutubeStatKeeper.Service.Models;
using YoutubeStatKeeper.Service.Pipeline;

namespace YoutubeStatKeeper.Service.Endpoints;

/// <summary>
/// 조회수가 기준을 넘은 영상과 넘은 시기를 조회하는 API입니다.
/// </summary>
public static class MilestoneEndpoints
{
    /// <summary>
    /// 요청에 views가 없을 때의 기준 조회수입니다.
    /// </summary>
    internal const long DefaultViews = 1_000_000;

    /// <summary>
    /// 조회수 돌파 기록 엔드포인트를 연결합니다.
    /// </summary>
    /// <param name="app">웹 앱.</param>
    public static void MapMilestoneEndpoints(this WebApplication app) =>
        app.MapGet("/milestones", GetMilestonesAsync)
            .WithTags(ApiDocs.RankingTag)
            .WithTitle("조회수 돌파 기록")
            .WithParameter("views", note: $"기본값은 {DefaultViews}입니다.")
            .WithLimit();

    /// <summary>
    /// GET /milestones 요청을 처리하며, 조회수가 기준 이상인 영상을 최근에 넘은 순서로 반환합니다.
    /// </summary>
    /// <remarks>
    /// 영상은 lastBelow와 firstReached의 수집 시각 사이에 기준을 넘었습니다.
    /// lastBelow가 null이면 첫 기록부터 기준 이상이었으므로, 게시한 뒤 firstReached 전에 넘었다는 것만 알 수 있습니다.
    /// </remarks>
    /// <param name="views">기준 조회수. 1 이상이어야 합니다.</param>
    /// <param name="limit">조회할 영상 수. 범위를 벗어나면 가장 가까운 값으로 맞춥니다.</param>
    /// <param name="offset">건너뛸 영상 수. 음수면 0으로 맞춥니다.</param>
    /// <param name="dbContext">DB 컨텍스트.</param>
    /// <param name="runStore">마지막 성공 run을 읽을 run 저장소.</param>
    /// <param name="cancellationToken">요청 취소 토큰.</param>
    /// <returns>조회수 돌파 기록. 기준이 잘못되었으면 400.</returns>
    internal static async Task<Results<Ok<MilestoneListResponse>, ValidationProblem>> GetMilestonesAsync(
        long? views,
        int? limit,
        int? offset,
        AppDbContext dbContext,
        RunStore runStore,
        CancellationToken cancellationToken)
    {
        // 기준을 정합니다. 범위 안으로 맞추면 요청과 다른 기준의 기록이 나가므로 거절합니다.
        long threshold = views ?? DefaultViews;
        if (threshold < 1)
            return ListRequest.Invalid("views", "views는 1 이상이어야 합니다.");

        // 조회수가 기준 이상인 영상마다 기준 이상으로 기록한 첫 run과, 그 직전에 기록한 run을 찾습니다.
        IQueryable<VideoStatsHistory> stats = dbContext.VideoStatsHistories.AsNoTracking();
        var reached = dbContext.Videos
            .AsNoTracking()
            .Where(v => v.ViewCount >= threshold)
            .Select(v => new
            {
                Video = v,
                FirstReached = stats
                    .Where(s => s.VideoId == v.VideoId && s.ViewCount >= threshold)
                    .Min(s => (int?)s.RunId),
            })
            .Where(x => x.FirstReached != null)
            .Select(x => new
            {
                x.Video,
                x.FirstReached,
                LastBelow = stats
                    .Where(s => s.VideoId == x.Video.VideoId && s.RunId < x.FirstReached && s.ViewCount != null)
                    .Max(s => (int?)s.RunId),
            });

        // 전체 수를 세고, 기준 미만이던 마지막 시각이 늦은 순서로 한 페이지를 읽습니다.
        // 기준 미만인 기록이 없으면 게시 시각을 대신 써서, 뒤늦게 추적한 영상이 최근에 넘은 영상보다 앞서지 않게 합니다.
        int total = await reached.CountAsync(cancellationToken);
        var page = await reached
            .LeftJoin(
                dbContext.Runs.AsNoTracking(),
                x => x.LastBelow,
                r => (int?)r.Id,
                (x, r) => new { x.Video, x.FirstReached, x.LastBelow, After = (DateTime?)r!.StartedAt ?? x.Video.Metadata.PublishedAt })
            .OrderByDescending(x => x.After)
            .ThenBy(x => x.Video.VideoId)
            .Page(limit, offset)
            .Select(x => new
            {
                x.Video.VideoId,
                x.Video.Metadata.Title,
                x.Video.Metadata.ChannelId,
                x.Video.Metadata.ChannelTitle,
                x.Video.Metadata.PublishedAt,
                x.Video.Metadata.DurationSeconds,
                x.Video.Metadata.PrivacyStatus,
                x.Video.Status,
                ViewCount = x.Video.ViewCount!.Value,
                FirstReached = x.FirstReached!.Value,
                x.LastBelow,
            })
            .ToListAsync(cancellationToken);

        // 페이지에 나온 run의 수집 시각과 그때의 조회수를 읽습니다.
        List<string> videoIds = page.Select(x => x.VideoId).ToList();
        List<int> runIds = page.Select(x => x.FirstReached).Union(page.Select(x => x.LastBelow).OfType<int>()).ToList();
        Dictionary<(string VideoId, int RunId), ViewPointResponse> points = await stats
            .Where(s => videoIds.Contains(s.VideoId) && runIds.Contains(s.RunId) && s.ViewCount != null)
            .Join(
                dbContext.Runs.AsNoTracking(),
                s => s.RunId,
                r => r.Id,
                (s, r) => new { s.VideoId, Point = new ViewPointResponse(r.Id, r.StartedAt, s.ViewCount!.Value) })
            .ToDictionaryAsync(x => (x.VideoId, x.Point.RunId), x => x.Point, cancellationToken);

        // 영상마다 넘기 전후의 기록을 붙입니다.
        Run? lastSucceeded = await runStore.FindLastSucceededAsync(cancellationToken);
        List<MilestoneResponse> items = page
            .Select(x => new MilestoneResponse(
                x.VideoId, x.Title, x.ChannelId, x.ChannelTitle, x.PublishedAt, x.DurationSeconds, x.PrivacyStatus,
                x.Status, x.ViewCount,
                x.LastBelow is { } lastBelow ? points[(x.VideoId, lastBelow)] : null,
                points[(x.VideoId, x.FirstReached)]))
            .ToList();
        return TypedResults.Ok(
            new MilestoneListResponse(threshold, lastSucceeded?.Id, lastSucceeded?.StartedAt, total, items));
    }
}
