namespace YoutubeStatKeeper.Core.Models;

public class VideoStatsDaily
{
    public required string VideoId { get; set; }
    public required DateOnly SnapshotDate { get; set; }
    public long? ViewCount { get; set; }
    public long? LikeCount { get; set; }
    public long? CommentCount { get; set; }

    // 이 행을 마지막으로 쓴 run
    public required int RunId { get; set; }

    public Video? Video { get; set; }
}
