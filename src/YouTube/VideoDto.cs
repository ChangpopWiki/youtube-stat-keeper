using YoutubeStatKeeper.Service.Models;

namespace YoutubeStatKeeper.Service.YouTube;

/// <summary>
/// YouTube videos.list 응답에서 필요한 값만 옮긴 영상 데이터입니다.
/// </summary>
/// <param name="VideoId">영상 ID.</param>
/// <param name="Metadata">영상 메타데이터.</param>
/// <param name="ViewCount">조회수.</param>
/// <param name="LikeCount">좋아요 수.</param>
/// <param name="CommentCount">댓글 수.</param>
/// <param name="ThumbnailUrl">가장 큰 썸네일의 URL.</param>
public record VideoDto(
    string VideoId,
    VideoMetadata Metadata,
    long? ViewCount,
    long? LikeCount,
    long? CommentCount,
    string? ThumbnailUrl = null) : IYouTubeResource<VideoMetadata>
{
    /// <inheritdoc/>
    string IYouTubeResource<VideoMetadata>.Id => VideoId;
}
