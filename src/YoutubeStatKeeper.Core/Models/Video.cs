namespace YoutubeStatKeeper.Core.Models;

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
    /// 수집 상태를 가져오거나 설정합니다.
    /// </summary>
    public CollectionStatus Status { get; set; } = CollectionStatus.Available;

    /// <summary>
    /// 이 행을 마지막으로 고친 UTC 시각을 가져오거나 설정합니다.
    /// </summary>
    public DateTime UpdatedAt { get; set; }

    /// <inheritdoc/>
    string ITrackedEntity<VideoMetadata>.Id => VideoId;
}
