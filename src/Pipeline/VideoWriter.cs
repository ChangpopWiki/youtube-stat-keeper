using YoutubeStatKeeper.Service.Data;
using YoutubeStatKeeper.Service.Models;
using YoutubeStatKeeper.Service.YouTube;

namespace YoutubeStatKeeper.Service.Pipeline;

/// <summary>
/// 영상 쪽 DB 쓰기를 모두 맡는 기록기입니다.
/// 반영 규칙은 <see cref="TrackedWriter{TEntity, TDto, TMetadata}"/>에 있고, 여기에는 영상의 필드 매핑만 둡니다.
/// </summary>
/// <param name="dbContext">쓰기를 모을 DB 컨텍스트. 저장은 호출자가 합니다.</param>
/// <param name="time">갱신 시각에 쓰는 시계.</param>
public class VideoWriter(AppDbContext dbContext, TimeProvider time)
    : TrackedWriter<Video, VideoDto, VideoMetadata>(dbContext, time)
{
    /// <summary>
    /// 기록기가 DB 쿼리에서 ID 속성을 가리킬 때 읽으며, 여기서는 영상 행의 ID 속성 이름을 가져옵니다.
    /// </summary>
    protected override string KeyName => nameof(Video.VideoId);

    /// <summary>
    /// 기록기가 새 영상을 추가할 때 호출하며, 여기서는 ID와 메타데이터만 채운 영상 행을 만듭니다.
    /// </summary>
    /// <param name="dto">추가할 영상.</param>
    /// <returns>새 영상 행.</returns>
    protected override Video NewEntity(VideoDto dto) => new() { VideoId = dto.VideoId, Metadata = dto.Metadata };

    /// <summary>
    /// 기록기가 영상을 추가하거나 갱신할 때 호출하며, 여기서는 조회수·좋아요 수·댓글 수와 썸네일 URL을 영상 행에 옮깁니다.
    /// </summary>
    /// <param name="entity">대상 영상 행.</param>
    /// <param name="dto">API가 반환한 영상.</param>
    protected override void CopyCurrentStats(Video entity, VideoDto dto)
    {
        entity.ViewCount = dto.ViewCount;
        entity.LikeCount = dto.LikeCount;
        entity.CommentCount = dto.CommentCount;
        entity.ThumbnailUrl = dto.ThumbnailUrl;
    }

    /// <summary>
    /// 기록기가 영상마다 이번 run의 통계를 남길 때 호출하며, 여기서는 조회수·좋아요 수·댓글 수를 담은 영상 통계 이력 행을 만듭니다.
    /// </summary>
    /// <param name="dto">통계를 기록할 영상.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>새 영상 통계 이력 행.</returns>
    protected override object NewStatsHistory(VideoDto dto, Run run) => new VideoStatsHistory
    {
        VideoId = dto.VideoId,
        RunId = run.Id,
        ViewCount = dto.ViewCount,
        LikeCount = dto.LikeCount,
        CommentCount = dto.CommentCount
    };

    /// <summary>
    /// 기록기가 영상을 추가하거나 메타데이터가 바뀌었을 때 호출하며, 여기서는 영상 메타데이터 이력 행을 만듭니다.
    /// </summary>
    /// <param name="dto">기록할 영상.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>새 영상 메타데이터 이력 행.</returns>
    protected override object NewMetadataHistory(VideoDto dto, Run run) => new VideoMetadataHistory
    {
        VideoId = dto.VideoId,
        Metadata = dto.Metadata,
        RecordedDate = KstDate.DateOf(run.StartedAt),
        RunId = run.Id
    };

    /// <summary>
    /// 기록기가 영상의 상태가 바뀌었을 때 호출하며, 여기서는 영상 상태 이력 행을 만듭니다.
    /// </summary>
    /// <param name="id">영상 ID.</param>
    /// <param name="status">바뀐 뒤의 상태.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>새 영상 상태 이력 행.</returns>
    protected override object NewStatusHistory(string id, TrackingStatus status, Run run) => new VideoStatusHistory
    {
        VideoId = id,
        Status = status,
        RecordedDate = KstDate.DateOf(run.StartedAt),
        RunId = run.Id
    };
}
