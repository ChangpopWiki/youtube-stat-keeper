namespace YoutubeStatKeeper.Core.YouTube;

public record VideoDto(
    string VideoId,
    string Title,
    string ChannelId,
    string ChannelTitle,
    DateTime? PublishedAt,
    int DurationSeconds,
    string? Tags,
    string? Description,
    string? CategoryId,
    long? ViewCount,
    long? LikeCount,
    long? CommentCount
);
