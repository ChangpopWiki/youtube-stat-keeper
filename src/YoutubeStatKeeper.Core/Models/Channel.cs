namespace YoutubeStatKeeper.Core.Models;

public class Channel
{
    public string ChannelId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? CustomUrl { get; set; }
    public DateTime? PublishedAt { get; set; }
    public long? SubscriberCount { get; set; }
    public long? ViewCount { get; set; }
    public long? VideoCount { get; set; }
    public bool IsAvailable { get; set; } = true;
    public bool IsTracked { get; set; } = true;
    public DateTime UpdatedAt { get; set; }
}
