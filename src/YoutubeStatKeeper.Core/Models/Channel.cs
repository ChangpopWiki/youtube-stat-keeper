namespace YoutubeStatKeeper.Core.Models;

public class Channel
{
    public required string ChannelId { get; set; }
    public required ChannelMetadata Metadata { get; set; }
    public long? SubscriberCount { get; set; }
    public bool? HiddenSubscriberCount { get; set; }
    public long? ViewCount { get; set; }
    public long? VideoCount { get; set; }
    public CollectionStatus Status { get; set; } = CollectionStatus.Available;
    public DateTime UpdatedAt { get; set; }
}
