namespace YoutubeStatKeeper.Core.Models;

public class VideoMetadataHistory
{
    public int Id { get; set; }
    public string VideoId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string ChannelId { get; set; } = string.Empty;
    public string ChannelTitle { get; set; } = string.Empty;
    public DateTime? PublishedAt { get; set; }
    public int Duration { get; set; }
    public string? Tags { get; set; }
    public string? Description { get; set; }
    public string? CategoryId { get; set; }
    public DateOnly RecordedDate { get; set; }

    public Video? Video { get; set; }
}
