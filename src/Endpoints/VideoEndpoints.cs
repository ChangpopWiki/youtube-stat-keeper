using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Service.Data;
using YoutubeStatKeeper.Service.Models;

namespace YoutubeStatKeeper.Service.Endpoints;

/// <summary>
/// /videos 아래의 영상 조회 API입니다.
/// </summary>
public static class VideoEndpoints
{
    /// <summary>
    /// 영상 조회 엔드포인트를 연결합니다.
    /// </summary>
    /// <param name="app">웹 앱.</param>
    public static void MapVideoEndpoints(this WebApplication app)
    {
        // 같은 경로 아래로 묶습니다.
        RouteGroupBuilder group = app.MapGroup("/videos");

        // 조회 엔드포인트를 연결합니다.
        group.MapGet("/{videoId}", GetVideoAsync);
        group.MapGet("/{videoId}/history", GetVideoHistoryAsync);
        group.MapGet("/{videoId}/metadata-history", GetVideoMetadataHistoryAsync);
        group.MapGet("/{videoId}/status-history", GetVideoStatusHistoryAsync);
    }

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
    /// GET /videos/{videoId}/history 요청을 처리하며, 일일 통계를 날짜 오름차순으로 돌려줍니다.
    /// </summary>
    /// <param name="videoId">영상 ID.</param>
    /// <param name="from">시작 날짜(KST, 포함). 없으면 처음부터.</param>
    /// <param name="to">끝 날짜(KST, 포함). 없으면 끝까지.</param>
    /// <param name="dbContext">DB 컨텍스트.</param>
    /// <param name="cancellationToken">요청 취소 토큰.</param>
    /// <returns>일일 통계 목록.</returns>
    private static async Task<Ok<List<VideoStatsResponse>>> GetVideoHistoryAsync(
        string videoId,
        DateOnly? from,
        DateOnly? to,
        AppDbContext dbContext,
        CancellationToken cancellationToken)
    {
        // 영상의 통계를 고릅니다.
        IQueryable<VideoStatsDaily> query = dbContext.VideoStatsDailies.AsNoTracking().Where(v => v.VideoId == videoId);

        // 날짜 범위가 있으면 좁힙니다.
        if (from.HasValue)
            query = query.Where(v => v.SnapshotDate >= from.Value);
        if (to.HasValue)
            query = query.Where(v => v.SnapshotDate <= to.Value);

        // 날짜순으로 읽어 응답으로 바꿉니다.
        List<VideoStatsDaily> history = await query.OrderBy(v => v.SnapshotDate).ToListAsync(cancellationToken);
        return TypedResults.Ok(history.Select(VideoStatsResponse.From).ToList());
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
