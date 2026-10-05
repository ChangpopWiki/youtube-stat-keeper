namespace YoutubeStatKeeper.Core.Models;

public class VideoStatsDaily
{
    public string VideoId { get; set; } = string.Empty;
    public DateOnly SnapshotDate { get; set; }
    public long? ViewCount { get; set; }
    public long? LikeCount { get; set; }
    public long? CommentCount { get; set; }

    // 이 행을 마지막으로 쓴 run
    public int RunId { get; set; }

    public Video? Video { get; set; }
}
