using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Service.Data;
using YoutubeStatKeeper.Service.Models;
using YoutubeStatKeeper.Service.Pipeline;

namespace YoutubeStatKeeper.Service.Endpoints;

/// <summary>
/// /channels 아래의 채널 조회 API입니다.
/// </summary>
public static class ChannelEndpoints
{
    /// <summary>
    /// 채널 조회 엔드포인트를 연결합니다.
    /// </summary>
    /// <param name="app">웹 앱.</param>
    public static void MapChannelEndpoints(this WebApplication app)
    {
        // 같은 경로 아래로 묶습니다.
        RouteGroupBuilder group = app.MapGroup("/channels");

        // 조회 엔드포인트를 연결합니다.
        group.MapGet("/", GetChannelsAsync);
        group.MapGet("/{channelId}", GetChannelAsync);
        group.MapGet("/{channelId}/history", GetChannelHistoryAsync);
        group.MapGet("/{channelId}/metadata-history", GetChannelMetadataHistoryAsync);
        group.MapGet("/{channelId}/status-history", GetChannelStatusHistoryAsync);
    }

    /// <summary>
    /// GET /channels 요청을 처리하며, 조건에 맞는 채널의 요약을 반환합니다.
    /// </summary>
    /// <param name="status">이 추적 상태인 채널만 남깁니다. 없으면 모든 상태.</param>
    /// <param name="sort">정렬 기준. 앞에 -가 붙으면 내림차순이고, 없으면 <see cref="ChannelSort.Default"/>입니다.</param>
    /// <param name="limit">조회할 채널 수. 1에서 <see cref="ListRequest.MaxLimit"/> 사이로 맞춥니다.</param>
    /// <param name="offset">건너뛸 채널 수. 음수면 0으로 맞춥니다.</param>
    /// <param name="dbContext">DB 컨텍스트.</param>
    /// <param name="runStore">마지막 성공 run을 읽을 run 저장소.</param>
    /// <param name="cancellationToken">요청 취소 토큰.</param>
    /// <returns>채널 목록. 조건이 잘못되었으면 400.</returns>
    private static async Task<Results<Ok<ChannelListResponse>, ValidationProblem>> GetChannelsAsync(
        string? status,
        string? sort,
        int? limit,
        int? offset,
        AppDbContext dbContext,
        RunStore runStore,
        CancellationToken cancellationToken)
    {
        // 추적 상태로 거릅니다.
        IQueryable<Channel> channels = dbContext.Channels.AsNoTracking();
        if (status is not null)
        {
            if (ListRequest.ParseStatus(status) is not { } trackingStatus)
                return ListRequest.Invalid("status", ListRequest.StatusMessage);
            channels = channels.Where(c => c.Status == trackingStatus);
        }

        // 정렬합니다.
        IQueryable<ChannelRow>? sorted = channels.WithTrackedVideoCount(dbContext).SortedBy(sort ?? ChannelSort.Default);
        if (sorted is null)
            return ListRequest.Invalid(
                "sort",
                "sort는 viewCount, subscriberCount, videoCount, trackedVideoCount 중 하나여야 하며, 앞에 -를 붙이면 내림차순입니다.");

        // 전체 수를 세고, 범위 안으로 맞춘 페이지 하나를 읽습니다.
        int total = await channels.CountAsync(cancellationToken);
        List<ChannelSummaryResponse> items = await sorted
            .Page(limit, offset)
            .Select(ChannelSummaryResponse.FromRow)
            .ToListAsync(cancellationToken);
        Run? lastSucceeded = await runStore.FindLastSucceededAsync(cancellationToken);
        return TypedResults.Ok(new ChannelListResponse(lastSucceeded?.Id, lastSucceeded?.StartedAt, total, items));
    }

    /// <summary>
    /// GET /channels/{channelId} 요청을 처리하며, 채널의 최신 정보를 반환합니다.
    /// </summary>
    /// <param name="channelId">채널 ID.</param>
    /// <param name="dbContext">DB 컨텍스트.</param>
    /// <param name="cancellationToken">요청 취소 토큰.</param>
    /// <returns>채널 정보. 없으면 404.</returns>
    private static async Task<Results<Ok<ChannelResponse>, NotFound>> GetChannelAsync(
        string channelId, AppDbContext dbContext, CancellationToken cancellationToken)
    {
        Channel? channel = await dbContext.Channels
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.ChannelId == channelId, cancellationToken);
        return channel is null ? TypedResults.NotFound() : TypedResults.Ok(ChannelResponse.From(channel));
    }

    /// <summary>
    /// GET /channels/{channelId}/history 요청을 처리하며, run마다 남은 통계를 수집 시각 오름차순으로 반환합니다.
    /// </summary>
    /// <param name="channelId">채널 ID.</param>
    /// <param name="from">시작 날짜(KST, 포함). 없으면 처음부터.</param>
    /// <param name="to">끝 날짜(KST, 포함). 없으면 끝까지.</param>
    /// <param name="dbContext">DB 컨텍스트.</param>
    /// <param name="cancellationToken">요청 취소 토큰.</param>
    /// <returns>run별 통계 목록.</returns>
    private static async Task<Ok<List<ChannelStatsResponse>>> GetChannelHistoryAsync(
        string channelId,
        DateOnly? from,
        DateOnly? to,
        AppDbContext dbContext,
        CancellationToken cancellationToken)
    {
        // 범위 안에 시작한 run이 남긴 채널의 통계를 수집 시각순으로 읽어 응답으로 바꿉니다.
        IQueryable<Run> runs = dbContext.Runs.AsNoTracking().StartedWithin(from, to);
        List<ChannelStatsResponse> history = await dbContext.ChannelStatsHistories
            .AsNoTracking()
            .Where(s => s.ChannelId == channelId)
            .Join(runs, s => s.RunId, r => r.Id, (s, r) => new { Stats = s, r.StartedAt })
            .OrderBy(x => x.StartedAt)
            .Select(x => ChannelStatsResponse.From(x.Stats, x.StartedAt))
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(history);
    }

    /// <summary>
    /// GET /channels/{channelId}/metadata-history 요청을 처리하며, 메타데이터 이력을 최신순으로 반환합니다.
    /// </summary>
    /// <param name="channelId">채널 ID.</param>
    /// <param name="dbContext">DB 컨텍스트.</param>
    /// <param name="cancellationToken">요청 취소 토큰.</param>
    /// <returns>메타데이터 이력 목록.</returns>
    private static async Task<Ok<List<ChannelMetadataResponse>>> GetChannelMetadataHistoryAsync(
        string channelId,
        AppDbContext dbContext,
        CancellationToken cancellationToken)
    {
        // 최신순으로 읽습니다.
        List<ChannelMetadataHistory> history = await dbContext.ChannelMetadataHistories
            .AsNoTracking()
            .Where(c => c.ChannelId == channelId)
            .OrderByDescending(c => c.RecordedDate)
            .ThenByDescending(c => c.Id)
            .ToListAsync(cancellationToken);

        // 응답으로 바꿉니다.
        return TypedResults.Ok(history.Select(ChannelMetadataResponse.From).ToList());
    }

    /// <summary>
    /// GET /channels/{channelId}/status-history 요청을 처리하며, 상태 이력을 최신순으로 반환합니다.
    /// </summary>
    /// <param name="channelId">채널 ID.</param>
    /// <param name="dbContext">DB 컨텍스트.</param>
    /// <param name="cancellationToken">요청 취소 토큰.</param>
    /// <returns>상태 이력 목록.</returns>
    private static async Task<Ok<List<StatusHistoryResponse>>> GetChannelStatusHistoryAsync(
        string channelId,
        AppDbContext dbContext,
        CancellationToken cancellationToken)
    {
        // 최신순으로 읽습니다.
        List<ChannelStatusHistory> history = await dbContext.ChannelStatusHistories
            .AsNoTracking()
            .Where(c => c.ChannelId == channelId)
            .OrderByDescending(c => c.RecordedDate)
            .ThenByDescending(c => c.Id)
            .ToListAsync(cancellationToken);

        // 응답으로 바꿉니다.
        return TypedResults.Ok(history.Select(StatusHistoryResponse.From).ToList());
    }
}
