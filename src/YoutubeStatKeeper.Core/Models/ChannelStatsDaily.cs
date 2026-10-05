namespace YoutubeStatKeeper.Core.Models;

public class ChannelStatsDaily
{
    public string ChannelId { get; set; } = string.Empty;
    public DateOnly SnapshotDate { get; set; }
    public long? SubscriberCount { get; set; }
    public long? ViewCount { get; set; }
    public long? VideoCount { get; set; }

    // 이 행을 마지막으로 쓴 run
    public int RunId { get; set; }

    public Channel? Channel { get; set; }
}
