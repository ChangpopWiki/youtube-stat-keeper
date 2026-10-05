namespace YoutubeStatKeeper.Core.Models;

public class Channel
{
    public string ChannelId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? CustomUrl { get; set; }
    public DateTime? PublishedAt { get; set; }
    public long? SubscriberCount { get; set; }
    public bool? HiddenSubscriberCount { get; set; }
    public long? ViewCount { get; set; }
    public long? VideoCount { get; set; }
    public CollectionStatus Status { get; set; } = CollectionStatus.Available;
    public DateTime UpdatedAt { get; set; }
}
