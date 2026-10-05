namespace YoutubeStatKeeper.Core.Models;

public class VideoStatusHistory
{
    public int Id { get; set; }
    public string VideoId { get; set; } = string.Empty;
    public CollectionStatus Status { get; set; }
    public DateOnly RecordedDate { get; set; }
    public int RunId { get; set; }

    public Video? Video { get; set; }
}
