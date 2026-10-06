namespace YoutubeStatKeeper.Core.Models;

public class ChannelStatsDaily
{
    public required string ChannelId { get; set; }
    public required DateOnly SnapshotDate { get; set; }
    public long? SubscriberCount { get; set; }
    public long? ViewCount { get; set; }
    public long? VideoCount { get; set; }

    // 이 행을 마지막으로 쓴 run
    public required int RunId { get; set; }

    public Channel? Channel { get; set; }
}
