namespace YoutubeStatKeeper.Service.Models;

/// <summary>
/// 추적 중인 영상의 최신 메타데이터와 통계를 담는 엔티티입니다.
/// </summary>
public class Video : ITrackedEntity<VideoMetadata>
{
    /// <summary>
    /// YouTube 영상 ID를 가져오거나 설정합니다.
    /// </summary>
    public required string VideoId { get; set; }

    /// <summary>
    /// 가장 최근에 수집한 영상 메타데이터를 가져오거나 설정합니다.
    /// </summary>
    public required VideoMetadata Metadata { get; set; }

    /// <summary>
    /// 조회수를 가져오거나 설정합니다. API가 값을 주지 않으면 null입니다.
    /// </summary>
    public long? ViewCount { get; set; }

    /// <summary>
    /// 좋아요 수를 가져오거나 설정합니다. API가 값을 주지 않으면 null입니다.
    /// </summary>
    public long? LikeCount { get; set; }

    /// <summary>
    /// 댓글 수를 가져오거나 설정합니다. API가 값을 주지 않으면 null입니다.
    /// </summary>
    public long? CommentCount { get; set; }

    /// <summary>
    /// 가장 큰 썸네일의 URL을 가져오거나 설정합니다. 아직 수집하지 않았거나 API가 값을 주지 않으면 null입니다.
    /// 이미지를 교체해도 URL은 그대로이고 있는 크기가 달라질 때만 바뀌므로, 메타데이터에 넣지 않고 최신 값만 둡니다.
    /// </summary>
    public string? ThumbnailUrl { get; set; }

    /// <summary>
    /// 추적 상태를 가져오거나 설정합니다.
    /// </summary>
    public TrackingStatus Status { get; set; } = TrackingStatus.Available;

    /// <summary>
    /// 이 행을 마지막으로 고친 UTC 시각을 가져오거나 설정합니다.
    /// </summary>
    public DateTime UpdatedAt { get; set; }

    /// <inheritdoc/>
    string ITrackedEntity<VideoMetadata>.Id => VideoId;
}
