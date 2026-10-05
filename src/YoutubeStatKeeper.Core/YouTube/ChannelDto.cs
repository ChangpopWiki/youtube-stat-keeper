namespace YoutubeStatKeeper.Core.YouTube;

public record ChannelDto(
    string ChannelId,
    string Title,
    string? Description,
    string? CustomUrl,
    DateTime? PublishedAt,
    long? SubscriberCount,
    long? ViewCount,
    long? VideoCount,
    bool? HiddenSubscriberCount = null
);
