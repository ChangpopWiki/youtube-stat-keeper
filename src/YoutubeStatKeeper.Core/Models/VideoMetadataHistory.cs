namespace YoutubeStatKeeper.Core.Models;

public class VideoMetadataHistory
{
    public int Id { get; set; }
    public required string VideoId { get; set; }
    public required VideoMetadata Metadata { get; set; }
    public required DateOnly RecordedDate { get; set; }
    public required int RunId { get; set; }

    public Video? Video { get; set; }
}
