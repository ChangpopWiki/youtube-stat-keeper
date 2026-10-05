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
    public string? PrivacyStatus { get; set; }
    public bool? Embeddable { get; set; }
    public bool? MadeForKids { get; set; }
    public string? RegionAllowed { get; set; }
    public string? RegionBlocked { get; set; }
    public bool? IsAgeRestricted { get; set; }
    public DateTime? ScheduledStartAt { get; set; }
    public DateTime? ActualStartAt { get; set; }
    public DateTime? ActualEndAt { get; set; }
    public long? ViewCount { get; set; }
    public long? LikeCount { get; set; }
    public long? CommentCount { get; set; }
    public CollectionStatus Status { get; set; } = CollectionStatus.Available;
    public DateTime UpdatedAt { get; set; }
}
