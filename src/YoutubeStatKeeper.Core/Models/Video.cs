namespace YoutubeStatKeeper.Core.Models;

public class Video
{
    public string VideoId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string ChannelId { get; set; } = string.Empty;
    public string ChannelTitle { get; set; } = string.Empty;
    public DateTime? PublishedAt { get; set; }
    public int Duration { get; set; }
    public string? Tags { get; set; }
    public string? Description { get; set; }
    public string? CategoryId { get; set; }
    public long? ViewCount { get; set; }
    public long? LikeCount { get; set; }
    public long? CommentCount { get; set; }
    public bool IsAvailable { get; set; } = true;
    public bool IsTracked { get; set; } = true;
    public DateTime UpdatedAt { get; set; }
}
