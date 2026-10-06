namespace YoutubeStatKeeper.Core.Models;

public class Video
{
    public required string VideoId { get; set; }
    public required VideoMetadata Metadata { get; set; }
    public long? ViewCount { get; set; }
    public long? LikeCount { get; set; }
    public long? CommentCount { get; set; }
    public CollectionStatus Status { get; set; } = CollectionStatus.Available;
    public DateTime UpdatedAt { get; set; }
}
