using YoutubeStatKeeper.Service.Data;
using YoutubeStatKeeper.Service.Models;

namespace YoutubeStatKeeper.Service.Endpoints;

/// <summary>
/// 영상과, 이력에서 구한 값을 함께 읽는 조회 결과입니다.
/// </summary>
internal sealed class VideoRow
{
    /// <summary>
    /// 영상을 가져오거나 설정합니다.
    /// </summary>
    public required Video Video { get; init; }

    /// <summary>
    /// 지금 추적 상태를 처음 기록한 run의 시작 UTC 시각을 가져오거나 설정합니다. 상태 이력이 없으면 null입니다.
    /// </summary>
    public required DateTime? StatusSince { get; init; }
}

/// <summary>
/// 영상 조회에 이력에서 구한 값을 붙이는 도우미입니다.
/// </summary>
internal static class VideoRowQueries
{
    /// <summary>
    /// 영상마다 지금 추적 상태가 시작된 시각을 붙입니다.
    /// </summary>
    /// <param name="videos">조회할 영상.</param>
    /// <param name="dbContext">상태 이력을 읽을 DB 컨텍스트.</param>
    /// <returns>시각을 붙인 영상.</returns>
    public static IQueryable<VideoRow> WithStatusSince(this IQueryable<Video> videos, AppDbContext dbContext) =>
        // 상태 이력은 상태가 바뀔 때만 남으므로, 마지막 이력을 남긴 run이 지금 상태를 처음 기록한 run입니다.
        videos.Select(v => new VideoRow
        {
            Video = v,
            StatusSince = dbContext.VideoStatusHistories
                .Where(h => h.VideoId == v.VideoId)
                .OrderByDescending(h => h.RecordedDate)
                .ThenByDescending(h => h.Id)
                .Join(dbContext.Runs, h => h.RunId, r => r.Id, (h, r) => (DateTime?)r.StartedAt)
                .FirstOrDefault(),
        });
}
