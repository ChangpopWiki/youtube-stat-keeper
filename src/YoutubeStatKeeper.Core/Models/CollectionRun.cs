namespace YoutubeStatKeeper.Core.Models;

public class CollectionRun
{
    public int Id { get; set; }
    public required DateOnly SnapshotDate { get; set; }
    public required CollectionRunTrigger Trigger { get; set; }
    public required CollectionRunStatus Status { get; set; }
    public required DateTime StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public string? Error { get; set; }

    // 소스 조회 전에 실패하면 알 수 없으므로 null
    public int? SourceCount { get; set; }
    public int VideoCount { get; set; }
    public int NewVideoCount { get; set; }
    public int VideoMetadataChangeCount { get; set; }
    public int ChannelCount { get; set; }
    public int NewChannelCount { get; set; }
    public int ChannelMetadataChangeCount { get; set; }
    public int UnavailableTransitionCount { get; set; }
    public int UntrackedTransitionCount { get; set; }
    public int QuotaUnits { get; set; }
}
