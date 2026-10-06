using YoutubeStatKeeper.Core.Models;

namespace YoutubeStatKeeper.Core.YouTube;

public record VideoDto(
    string VideoId,
    VideoMetadata Metadata,
    long? ViewCount,
    long? LikeCount,
    long? CommentCount);
