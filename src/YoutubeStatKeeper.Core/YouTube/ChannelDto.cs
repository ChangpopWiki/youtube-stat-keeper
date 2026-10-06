using YoutubeStatKeeper.Core.Models;

namespace YoutubeStatKeeper.Core.YouTube;

public record ChannelDto(
    string ChannelId,
    ChannelMetadata Metadata,
    long? SubscriberCount,
    long? ViewCount,
    long? VideoCount,
    bool? HiddenSubscriberCount = null);
