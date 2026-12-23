using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Service.Data;
using YoutubeStatKeeper.Service.Models;
using YoutubeStatKeeper.Service.Pipeline;

namespace YoutubeStatKeeper.Service.Endpoints;

/// <summary>
/// /videos 아래의 영상 조회 API입니다.
/// </summary>
public static class VideoEndpoints
{
    /// <summary>
    /// 영상 목록 요청에 limit가 없을 때 돌려줄 영상 수입니다.
    /// </summary>
    internal const int DefaultVideoLimit = 50;

    /// <summary>
    /// 영상 목록 요청 하나로 돌려줄 수 있는 영상 수입니다. limit와 ids에 똑같이 적용합니다.
    /// </summary>
    internal const int MaxVideoLimit = 100;

    /// <summary>
    /// 영상 조회 엔드포인트를 연결합니다.
    /// </summary>
    /// <param name="app">웹 앱.</param>
    public static void MapVideoEndpoints(this WebApplication app)
    {
        // 같은 경로 아래로 묶습니다.
        RouteGroupBuilder group = app.MapGroup("/videos");

        // 조회 엔드포인트를 연결합니다.
        group.MapGet("/", GetVideosAsync);
        group.MapGet("/{videoId}", GetVideoAsync);
        group.MapGet("/{videoId}/history", GetVideoHistoryAsync);
        group.MapGet("/{videoId}/metadata-history", GetVideoMetadataHistoryAsync);
        group.MapGet("/{videoId}/status-history", GetVideoStatusHistoryAsync);
    }

    /// <summary>
    /// GET /videos 요청을 처리하며, 조건에 맞는 영상이나 ids로 지정한 영상의 요약을 돌려줍니다.
    /// </summary>
    /// <param name="query">목록 조건.</param>
    /// <param name="dbContext">DB 컨텍스트.</param>
    /// <param name="runStore">마지막 성공 run을 읽을 run 저장소.</param>
    /// <param name="cancellationToken">요청 취소 토큰.</param>
    /// <returns>영상 목록. 조건이 잘못되었으면 400.</returns>
    private static async Task<Results<Ok<VideoListResponse>, ValidationProblem>> GetVideosAsync(
        [AsParameters] VideoListQuery query,
        AppDbContext dbContext,
        RunStore runStore,
        CancellationToken cancellationToken)
    {
        // ids가 있으면 그 영상만 찾습니다. 값이 비어 있어도 전체 목록으로 넘어가지 않습니다.
        IQueryable<Video> videos = dbContext.Videos.AsNoTracking();
        Run? lastSucceeded = await runStore.FindLastSucceededAsync(cancellationToken);
        if (query.Ids is not null)
            return await FindVideosAsync(query, videos, lastSucceeded, cancellationToken);

        // 채널과 추적 상태로 거릅니다.
        if (query.ChannelId is not null)
            videos = videos.Where(v => v.Metadata.ChannelId == query.ChannelId);
        if (query.Status is not null)
        {
            // 숫자나 콤마로 이은 이름까지 받아들이는 Enum.TryParse 대신, 응답에 나오는 이름과 같은 값만 받습니다.
            if (Enum.GetNames<TrackingStatus>().Contains(query.Status) is false)
                return Invalid("status", $"status는 {string.Join(", ", Enum.GetNames<TrackingStatus>())} 중 하나여야 합니다.");

            var status = Enum.Parse<TrackingStatus>(query.Status);
            videos = videos.Where(v => v.Status == status);
        }

        // 정렬합니다.
        IQueryable<Video>? sorted = videos.SortedBy(query.Sort ?? VideoSort.Default);
        if (sorted is null)
            return Invalid("sort", "sort는 viewCount, likeCount, commentCount, publishedAt 중 하나여야 하며, 앞에 -를 붙이면 내림차순입니다.");

        // 전체 수를 세고, 범위 안으로 맞춘 페이지 하나를 읽습니다.
        int total = await videos.CountAsync(cancellationToken);
        List<VideoSummaryResponse> items = await sorted
            .Skip(Math.Max(query.Offset ?? 0, 0))
            .Take(Math.Clamp(query.Limit ?? DefaultVideoLimit, 1, MaxVideoLimit))
            .Select(VideoSummaryResponse.FromVideo)
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(new VideoListResponse(lastSucceeded?.Id, lastSucceeded?.StartedAt, total, items, []));
    }

    /// <summary>
    /// ids로 지정한 영상을 요청한 순서대로 찾고, 기록이 없는 ID를 따로 모읍니다.
    /// </summary>
    /// <param name="query">목록 조건. ids가 있어야 합니다.</param>
    /// <param name="videos">찾을 영상.</param>
    /// <param name="lastSucceeded">마지막 성공 run. 없으면 null.</param>
    /// <param name="cancellationToken">요청 취소 토큰.</param>
    /// <returns>영상 목록. 조건이 잘못되었으면 400.</returns>
    private static async Task<Results<Ok<VideoListResponse>, ValidationProblem>> FindVideosAsync(
        VideoListQuery query, IQueryable<Video> videos, Run? lastSucceeded, CancellationToken cancellationToken)
    {
        // ids는 대상과 순서를 모두 정하므로 다른 조건과 함께 받지 않습니다.
        if (query is not { ChannelId: null, Status: null, Sort: null, Limit: null, Offset: null })
            return Invalid("ids", "ids는 다른 파라미터와 함께 쓸 수 없습니다.");

        // 중복을 뺀 ID를 요청한 순서대로 모읍니다. 상한을 넘으면 일부만 돌려주지 않고 멈춥니다.
        List<string> ids = (query.Ids ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (ids.Count > MaxVideoLimit)
            return Invalid("ids", $"ids는 한 번에 {MaxVideoLimit}개까지 요청할 수 있습니다.");

        // 영상을 읽어 요청한 순서로 놓고, 기록이 없거나 형식이 틀린 ID는 따로 담습니다.
        Dictionary<string, VideoSummaryResponse> found = await videos
            .Where(v => ids.Contains(v.VideoId))
            .Select(VideoSummaryResponse.FromVideo)
            .ToDictionaryAsync(v => v.VideoId, cancellationToken);
        List<VideoSummaryResponse> items = ids.Where(found.ContainsKey).Select(id => found[id]).ToList();
        List<string> missing = ids.Where(id => found.ContainsKey(id) is false).ToList();
        return TypedResults.Ok(
            new VideoListResponse(lastSucceeded?.Id, lastSucceeded?.StartedAt, items.Count, items, missing));
    }

    /// <summary>
    /// 파라미터 하나가 잘못되었다는 400 응답을 만듭니다.
    /// </summary>
    /// <param name="parameter">잘못된 파라미터 이름.</param>
    /// <param name="message">잘못된 이유.</param>
    /// <returns>400 응답.</returns>
    private static ValidationProblem Invalid(string parameter, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [parameter] = [message] });

    /// <summary>
    /// GET /videos/{videoId} 요청을 처리하며, 영상의 최신 정보를 돌려줍니다.
    /// </summary>
    /// <param name="videoId">영상 ID.</param>
    /// <param name="dbContext">DB 컨텍스트.</param>
    /// <param name="cancellationToken">요청 취소 토큰.</param>
    /// <returns>영상 정보. 없으면 404.</returns>
    private static async Task<Results<Ok<VideoResponse>, NotFound>> GetVideoAsync(
        string videoId, AppDbContext dbContext, CancellationToken cancellationToken)
    {
        Video? video = await dbContext.Videos
            .AsNoTracking()
            .FirstOrDefaultAsync(v => v.VideoId == videoId, cancellationToken);
        return video is null ? TypedResults.NotFound() : TypedResults.Ok(VideoResponse.From(video));
    }

    /// <summary>
    /// GET /videos/{videoId}/history 요청을 처리하며, run마다 남은 통계를 수집 시각 오름차순으로 돌려줍니다.
    /// </summary>
    /// <param name="videoId">영상 ID.</param>
    /// <param name="from">시작 날짜(KST, 포함). 없으면 처음부터.</param>
    /// <param name="to">끝 날짜(KST, 포함). 없으면 끝까지.</param>
    /// <param name="dbContext">DB 컨텍스트.</param>
    /// <param name="cancellationToken">요청 취소 토큰.</param>
    /// <returns>run별 통계 목록.</returns>
    private static async Task<Ok<List<VideoStatsResponse>>> GetVideoHistoryAsync(
        string videoId,
        DateOnly? from,
        DateOnly? to,
        AppDbContext dbContext,
        CancellationToken cancellationToken)
    {
        // 범위 안에 시작한 run이 남긴 영상의 통계를 수집 시각순으로 읽어 응답으로 바꿉니다.
        IQueryable<Run> runs = dbContext.Runs.AsNoTracking().StartedWithin(from, to);
        List<VideoStatsResponse> history = await dbContext.VideoStatsHistories
            .AsNoTracking()
            .Where(s => s.VideoId == videoId)
            .Join(runs, s => s.RunId, r => r.Id, (s, r) => new { Stats = s, r.StartedAt })
            .OrderBy(x => x.StartedAt)
            .Select(x => VideoStatsResponse.From(x.Stats, x.StartedAt))
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(history);
    }

    /// <summary>
    /// GET /videos/{videoId}/metadata-history 요청을 처리하며, 메타데이터 이력을 최신순으로 돌려줍니다.
    /// </summary>
    /// <param name="videoId">영상 ID.</param>
    /// <param name="dbContext">DB 컨텍스트.</param>
    /// <param name="cancellationToken">요청 취소 토큰.</param>
    /// <returns>메타데이터 이력 목록.</returns>
    private static async Task<Ok<List<VideoMetadataResponse>>> GetVideoMetadataHistoryAsync(
        string videoId,
        AppDbContext dbContext,
        CancellationToken cancellationToken)
    {
        // 최신순으로 읽습니다.
        List<VideoMetadataHistory> history = await dbContext.VideoMetadataHistories
            .AsNoTracking()
            .Where(v => v.VideoId == videoId)
            .OrderByDescending(v => v.RecordedDate)
            .ThenByDescending(v => v.Id)
            .ToListAsync(cancellationToken);

        // 응답으로 바꿉니다.
        return TypedResults.Ok(history.Select(VideoMetadataResponse.From).ToList());
    }

    /// <summary>
    /// GET /videos/{videoId}/status-history 요청을 처리하며, 상태 이력을 최신순으로 돌려줍니다.
    /// </summary>
    /// <param name="videoId">영상 ID.</param>
    /// <param name="dbContext">DB 컨텍스트.</param>
    /// <param name="cancellationToken">요청 취소 토큰.</param>
    /// <returns>상태 이력 목록.</returns>
    private static async Task<Ok<List<StatusHistoryResponse>>> GetVideoStatusHistoryAsync(
        string videoId,
        AppDbContext dbContext,
        CancellationToken cancellationToken)
    {
        // 최신순으로 읽습니다.
        List<VideoStatusHistory> history = await dbContext.VideoStatusHistories
            .AsNoTracking()
            .Where(v => v.VideoId == videoId)
            .OrderByDescending(v => v.RecordedDate)
            .ThenByDescending(v => v.Id)
            .ToListAsync(cancellationToken);

        // 응답으로 바꿉니다.
        return TypedResults.Ok(history.Select(StatusHistoryResponse.From).ToList());
    }
}

/// <summary>
/// GET /videos의 쿼리 파라미터입니다.
/// </summary>
/// <param name="Ids">콤마로 이은 영상 ID. 있으면 다른 파라미터를 함께 쓸 수 없습니다.</param>
/// <param name="ChannelId">이 채널이 올린 영상만 남깁니다. 없으면 모든 채널.</param>
/// <param name="Status">이 추적 상태인 영상만 남깁니다. 없으면 모든 상태.</param>
/// <param name="Sort">정렬 기준. 앞에 -가 붙으면 내림차순이고, 없으면 <see cref="VideoSort.Default"/>입니다.</param>
/// <param name="Limit">돌려줄 영상 수. 1에서 <see cref="VideoEndpoints.MaxVideoLimit"/> 사이로 맞춥니다.</param>
/// <param name="Offset">건너뛸 영상 수. 음수면 0으로 맞춥니다.</param>
public sealed record VideoListQuery(
    string? Ids,
    string? ChannelId,
    string? Status,
    string? Sort,
    int? Limit,
    int? Offset);
