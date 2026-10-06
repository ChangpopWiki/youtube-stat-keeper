namespace YoutubeStatKeeper.Core.Models;

public class ChannelMetadataHistory
{
    public int Id { get; set; }
    public required string ChannelId { get; set; }
    public required ChannelMetadata Metadata { get; set; }
    public required DateOnly RecordedDate { get; set; }
    public required int RunId { get; set; }

    public Channel? Channel { get; set; }
}
