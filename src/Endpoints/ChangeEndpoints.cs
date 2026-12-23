using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Service.Data;
using YoutubeStatKeeper.Service.Models;

namespace YoutubeStatKeeper.Service.Endpoints;

/// <summary>
/// 두 run 사이의 영상·채널 변경 기록 API입니다.
/// </summary>
public static class ChangeEndpoints
{
    /// <summary>
    /// 변경 기록 엔드포인트를 연결합니다.
    /// </summary>
    /// <param name="app">웹 앱.</param>
    public static void MapChangeEndpoints(this WebApplication app) =>
        app.MapGet("/changes", GetChangesAsync)
            .WithTags(ApiDocs.CollectionTag)
            .WithTitle("영상·채널 변경 기록")
            .WithParameter("from", example: 0);

    /// <summary>
    /// GET /changes 요청을 처리하며, from 초과 to 이하의 run이 남긴 변경을 대상별 시간순으로 반환합니다.
    /// </summary>
    /// <remarks>
    /// run ID는 수집 실행 기록에서 확인합니다. from이 0이면 처음부터 봅니다.
    /// 제목 같은 정보와 추적 상태의 변경만 나오고, 조회수 같은 통계는 나오지 않습니다.
    /// </remarks>
    /// <param name="from">범위의 시작 run ID. 이 run의 변경은 포함하지 않습니다.</param>
    /// <param name="to">범위의 끝 run ID. 없으면 마지막 run.</param>
    /// <param name="dbContext">DB 컨텍스트.</param>
    /// <param name="cancellationToken">요청 취소 토큰.</param>
    /// <returns>변경 기록. 범위가 잘못되었으면 400.</returns>
    internal static async Task<Results<Ok<ChangeLogResponse>, ValidationProblem>> GetChangesAsync(
        int from, int? to, AppDbContext dbContext, CancellationToken cancellationToken)
    {
        // 끝 run을 정합니다. 없으면 마지막 run까지 봅니다.
        int toRunId = to ?? await dbContext.Runs.MaxAsync(r => (int?)r.Id, cancellationToken) ?? 0;

        // 범위가 음수이거나 뒤집혔으면 계산할 수 없어 멈춥니다.
        if (from < 0 || toRunId < from)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["from"] = ["from은 0 이상이고 to보다 클 수 없습니다."],
            });
        }

        // 시작 run이 시작한 KST 날짜를 구합니다. 0은 처음부터라는 뜻이고, 그 밖에 없는 run이면 시작 시점을 정할 수 없어 멈춥니다.
        DateOnly? fromDate = from == 0
            ? DateOnly.MinValue
            : await dbContext.Runs
                .Where(r => r.Id == from)
                .Select(r => (DateTime?)r.StartedAt)
                .FirstOrDefaultAsync(cancellationToken) is { } fromStartedAt
                ? KstDate.DateOf(fromStartedAt)
                : null;
        if (fromDate is null)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["from"] = [$"run {from}이 없습니다."],
            });
        }

        // 영상과 채널의 변경 기록을 모읍니다.
        var range = new RunRange(from, fromDate.Value, toRunId);
        List<TrackedChangesResponse> videos = await LoadVideoChangesAsync(range, dbContext, cancellationToken);
        List<TrackedChangesResponse> channels = await LoadChannelChangesAsync(range, dbContext, cancellationToken);
        return TypedResults.Ok(new ChangeLogResponse(from, toRunId, videos, channels));
    }

    /// <summary>
    /// 범위 안에 이력이 있는 영상의 이력을 범위 끝까지 읽어 변경 기록을 만듭니다.
    /// </summary>
    /// <param name="range">변경 기록을 모을 run 범위.</param>
    /// <param name="dbContext">DB 컨텍스트.</param>
    /// <param name="cancellationToken">요청 취소 토큰.</param>
    /// <returns>영상별 변경 기록.</returns>
    private static async Task<List<TrackedChangesResponse>> LoadVideoChangesAsync(
        RunRange range, AppDbContext dbContext, CancellationToken cancellationToken)
    {
        // 쿼리에 쓸 범위 경계를 꺼냅니다.
        int from = range.FromRunId;
        int to = range.ToRunId;

        // 범위 안에 메타데이터나 상태 이력이 있는 영상을 고릅니다.
        IQueryable<VideoMetadataHistory> metadata = dbContext.VideoMetadataHistories.AsNoTracking();
        IQueryable<VideoStatusHistory> statuses = dbContext.VideoStatusHistories.AsNoTracking();
        IQueryable<string> changedIds = metadata.Where(h => h.RunId > from && h.RunId <= to).Select(h => h.VideoId)
            .Union(statuses.Where(h => h.RunId > from && h.RunId <= to).Select(h => h.VideoId));

        // 그 영상들의 범위 끝까지의 이력과 현재 제목을 읽습니다(범위 앞 이력은 비교 기준으로 씁니다).
        List<MetadataSnapshot<VideoMetadata>> metadataHistory = await metadata
            .Where(h => h.RunId <= to && changedIds.Contains(h.VideoId))
            .Select(h => new MetadataSnapshot<VideoMetadata>(h.Id, h.VideoId, h.RunId, h.RecordedDate, h.Metadata))
            .ToListAsync(cancellationToken);
        List<StatusSnapshot> statusHistory = await statuses
            .Where(h => h.RunId <= to && changedIds.Contains(h.VideoId))
            .Select(h => new StatusSnapshot(h.Id, h.VideoId, h.RunId, h.RecordedDate, h.Status))
            .ToListAsync(cancellationToken);
        Dictionary<string, string> titles = await dbContext.Videos.AsNoTracking()
            .Where(v => changedIds.Contains(v.VideoId))
            .Select(v => new { v.VideoId, v.Metadata.Title })
            .ToDictionaryAsync(v => v.VideoId, v => v.Title, cancellationToken);

        return ChangeLog.Build(range, metadataHistory, statusHistory, MetadataChanges.VideoFields, titles);
    }

    /// <summary>
    /// 범위 안에 이력이 있는 채널의 이력을 범위 끝까지 읽어 변경 기록을 만듭니다.
    /// </summary>
    /// <param name="range">변경 기록을 모을 run 범위.</param>
    /// <param name="dbContext">DB 컨텍스트.</param>
    /// <param name="cancellationToken">요청 취소 토큰.</param>
    /// <returns>채널별 변경 기록.</returns>
    private static async Task<List<TrackedChangesResponse>> LoadChannelChangesAsync(
        RunRange range, AppDbContext dbContext, CancellationToken cancellationToken)
    {
        // 쿼리에 쓸 범위 경계를 꺼냅니다.
        int from = range.FromRunId;
        int to = range.ToRunId;

        // 범위 안에 메타데이터나 상태 이력이 있는 채널을 고릅니다.
        IQueryable<ChannelMetadataHistory> metadata = dbContext.ChannelMetadataHistories.AsNoTracking();
        IQueryable<ChannelStatusHistory> statuses = dbContext.ChannelStatusHistories.AsNoTracking();
        IQueryable<string> changedIds = metadata.Where(h => h.RunId > from && h.RunId <= to).Select(h => h.ChannelId)
            .Union(statuses.Where(h => h.RunId > from && h.RunId <= to).Select(h => h.ChannelId));

        // 그 채널들의 범위 끝까지의 이력과 현재 제목을 읽습니다(범위 앞 이력은 비교 기준으로 씁니다).
        List<MetadataSnapshot<ChannelMetadata>> metadataHistory = await metadata
            .Where(h => h.RunId <= to && changedIds.Contains(h.ChannelId))
            .Select(h => new MetadataSnapshot<ChannelMetadata>(h.Id, h.ChannelId, h.RunId, h.RecordedDate, h.Metadata))
            .ToListAsync(cancellationToken);
        List<StatusSnapshot> statusHistory = await statuses
            .Where(h => h.RunId <= to && changedIds.Contains(h.ChannelId))
            .Select(h => new StatusSnapshot(h.Id, h.ChannelId, h.RunId, h.RecordedDate, h.Status))
            .ToListAsync(cancellationToken);
        Dictionary<string, string> titles = await dbContext.Channels.AsNoTracking()
            .Where(c => changedIds.Contains(c.ChannelId))
            .Select(c => new { c.ChannelId, c.Metadata.Title })
            .ToDictionaryAsync(c => c.ChannelId, c => c.Title, cancellationToken);

        return ChangeLog.Build(range, metadataHistory, statusHistory, MetadataChanges.ChannelFields, titles);
    }
}
