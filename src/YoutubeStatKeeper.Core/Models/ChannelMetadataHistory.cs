namespace YoutubeStatKeeper.Core.Models;

public class ChannelMetadataHistory
{
    public int Id { get; set; }
    public string ChannelId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? CustomUrl { get; set; }
    public DateTime? PublishedAt { get; set; }
    public DateOnly RecordedDate { get; set; }
    public int RunId { get; set; }

    public Channel? Channel { get; set; }
}
