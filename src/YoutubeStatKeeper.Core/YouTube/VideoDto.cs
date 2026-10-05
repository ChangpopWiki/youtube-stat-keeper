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
    long? CommentCount,
    string? PrivacyStatus = null,
    bool? Embeddable = null,
    bool? MadeForKids = null,
    string? RegionAllowed = null,
    string? RegionBlocked = null,
    bool? IsAgeRestricted = null,
    DateTime? ScheduledStartAt = null,
    DateTime? ActualStartAt = null,
    DateTime? ActualEndAt = null
);
