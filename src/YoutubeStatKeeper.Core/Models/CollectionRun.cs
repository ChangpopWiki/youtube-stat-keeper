namespace YoutubeStatKeeper.Core.Models;

/// <summary>
/// 한 번의 수집 실행(run)과 그 결과 집계를 담는 엔티티입니다.
/// </summary>
public class CollectionRun
{
    /// <summary>
    /// run ID를 가져오거나 설정합니다.
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// 이 run이 기록하는 스냅숏 날짜(KST)를 가져오거나 설정합니다.
    /// </summary>
    public required DateOnly SnapshotDate { get; set; }

    /// <summary>
    /// run을 시작한 계기를 가져오거나 설정합니다.
    /// </summary>
    public required CollectionRunTrigger Trigger { get; set; }

    /// <summary>
    /// run의 진행 상태를 가져오거나 설정합니다.
    /// </summary>
    public required CollectionRunStatus Status { get; set; }

    /// <summary>
    /// 시작한 UTC 시각을 가져오거나 설정합니다.
    /// </summary>
    public required DateTime StartedAt { get; set; }

    /// <summary>
    /// 끝난 UTC 시각을 가져오거나 설정합니다. 실행 중이면 null입니다.
    /// </summary>
    public DateTime? FinishedAt { get; set; }

    /// <summary>
    /// 실패나 중단 사유를 가져오거나 설정합니다.
    /// </summary>
    public string? Error { get; set; }

    /// <summary>
    /// 소스가 준 영상 ID 수를 가져오거나 설정합니다. 소스 조회 전에 실패하면 알 수 없으므로 null입니다.
    /// </summary>
    public int? SourceCount { get; set; }

    /// <summary>
    /// API가 반환한 영상 수를 가져오거나 설정합니다.
    /// </summary>
    public int VideoCount { get; set; }

    /// <summary>
    /// 새로 추가한 영상 수를 가져오거나 설정합니다.
    /// </summary>
    public int NewVideoCount { get; set; }

    /// <summary>
    /// 메타데이터가 바뀐 영상 수를 가져오거나 설정합니다.
    /// </summary>
    public int VideoMetadataChangeCount { get; set; }

    /// <summary>
    /// 반환된 영상이 참조하는 채널 수를 가져오거나 설정합니다.
    /// </summary>
    public int ChannelCount { get; set; }

    /// <summary>
    /// 새로 추가한 채널 수를 가져오거나 설정합니다.
    /// </summary>
    public int NewChannelCount { get; set; }

    /// <summary>
    /// 메타데이터가 바뀐 채널 수를 가져오거나 설정합니다.
    /// </summary>
    public int ChannelMetadataChangeCount { get; set; }

    /// <summary>
    /// 이용 불가로 바뀐 영상과 채널 수의 합을 가져오거나 설정합니다.
    /// </summary>
    public int UnavailableTransitionCount { get; set; }

    /// <summary>
    /// 추적 제외로 바뀐 영상과 채널 수의 합을 가져오거나 설정합니다.
    /// </summary>
    public int UntrackedTransitionCount { get; set; }

    /// <summary>
    /// 이 run이 쓴 YouTube API 쿼터 유닛을 가져오거나 설정합니다.
    /// </summary>
    public int QuotaUnits { get; set; }
}
