namespace YoutubeStatKeeper.Core.Models;

public class VideoStatsDaily
{
    public string VideoId { get; set; } = string.Empty;
    public DateOnly SnapshotDate { get; set; }
    public long? ViewCount { get; set; }
    public long? LikeCount { get; set; }
    public long? CommentCount { get; set; }

    public Video? Video { get; set; }
}
