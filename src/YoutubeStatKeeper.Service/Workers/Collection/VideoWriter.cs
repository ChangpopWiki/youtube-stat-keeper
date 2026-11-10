using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.YouTube;

namespace YoutubeStatKeeper.Service.Workers.Collection;

/// <summary>
/// 영상 쪽 DB 쓰기를 모두 맡는 기록기입니다.
/// 반영 규칙은 <see cref="TrackedWriter{TEntity, TStats, TDto, TMetadata}"/>에 있고, 여기에는 영상의 필드 매핑만 둡니다.
/// </summary>
/// <param name="dbContext">쓰기를 모을 DB 컨텍스트. 저장은 호출자가 합니다.</param>
/// <param name="time">갱신 시각에 쓰는 시계.</param>
public class VideoWriter(AppDbContext dbContext, TimeProvider time)
    : TrackedWriter<Video, VideoStatsDaily, VideoDto, VideoMetadata>(dbContext, time)
{
    /// <summary>
    /// 기록기가 DB 쿼리에서 ID 속성을 가리킬 때 읽으며, 여기서는 영상 행과 영상 일일 통계 행이 함께 쓰는 ID 속성의 이름을 가져옵니다.
    /// </summary>
    protected override string KeyName => nameof(Video.VideoId);

    /// <summary>
    /// 기록기가 새 영상을 추가할 때 호출하며, 여기서는 ID와 메타데이터만 채운 영상 행을 만듭니다.
    /// </summary>
    /// <param name="dto">추가할 영상.</param>
    /// <returns>새 영상 행.</returns>
    protected override Video NewEntity(VideoDto dto) => new() { VideoId = dto.VideoId, Metadata = dto.Metadata };

    /// <summary>
    /// 기록기가 영상을 추가하거나 갱신할 때 호출하며, 여기서는 조회수·좋아요 수·댓글 수를 영상 행에 옮깁니다.
    /// </summary>
    /// <param name="entity">대상 영상 행.</param>
    /// <param name="dto">API가 반환한 영상.</param>
    protected override void CopyStats(Video entity, VideoDto dto)
    {
        entity.ViewCount = dto.ViewCount;
        entity.LikeCount = dto.LikeCount;
        entity.CommentCount = dto.CommentCount;
    }

    /// <summary>
    /// 기록기가 오늘자 통계 행이 없을 때 호출하며, 여기서는 ID·스냅숏 날짜·run만 채운 영상 일일 통계 행을 만듭니다.
    /// </summary>
    /// <param name="dto">통계를 기록할 영상.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>새 영상 일일 통계 행.</returns>
    protected override VideoStatsDaily NewStats(VideoDto dto, CollectionRun run) =>
        new() { VideoId = dto.VideoId, SnapshotDate = run.SnapshotDate, RunId = run.Id };

    /// <summary>
    /// 기록기가 오늘자 통계를 쓸 때 호출하며, 여기서는 조회수·좋아요 수·댓글 수를 영상 일일 통계 행에 옮깁니다.
    /// </summary>
    /// <param name="stats">대상 영상 일일 통계 행.</param>
    /// <param name="dto">API가 반환한 영상.</param>
    protected override void CopyStats(VideoStatsDaily stats, VideoDto dto)
    {
        stats.ViewCount = dto.ViewCount;
        stats.LikeCount = dto.LikeCount;
        stats.CommentCount = dto.CommentCount;
    }

    /// <summary>
    /// 기록기가 영상을 추가하거나 메타데이터가 바뀌었을 때 호출하며, 여기서는 영상 메타데이터 이력 행을 만듭니다.
    /// </summary>
    /// <param name="dto">기록할 영상.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>새 영상 메타데이터 이력 행.</returns>
    protected override object NewMetadataHistory(VideoDto dto, CollectionRun run) => new VideoMetadataHistory
    {
        VideoId = dto.VideoId,
        Metadata = dto.Metadata,
        RecordedDate = run.SnapshotDate,
        RunId = run.Id
    };

    /// <summary>
    /// 기록기가 영상의 상태가 바뀌었을 때 호출하며, 여기서는 영상 상태 이력 행을 만듭니다.
    /// </summary>
    /// <param name="id">영상 ID.</param>
    /// <param name="status">바뀐 뒤의 상태.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>새 영상 상태 이력 행.</returns>
    protected override object NewStatusHistory(string id, CollectionStatus status, CollectionRun run) => new VideoStatusHistory
    {
        VideoId = id,
        Status = status,
        RecordedDate = run.SnapshotDate,
        RunId = run.Id
    };
}
