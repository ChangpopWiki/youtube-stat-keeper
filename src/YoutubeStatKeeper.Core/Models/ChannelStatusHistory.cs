namespace YoutubeStatKeeper.Core.Models;

public class ChannelStatusHistory
{
    public int Id { get; set; }
    public string ChannelId { get; set; } = string.Empty;
    public CollectionStatus Status { get; set; }
    public DateOnly RecordedDate { get; set; }
    public int RunId { get; set; }

    public Channel? Channel { get; set; }
}
