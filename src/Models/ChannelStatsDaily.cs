namespace YoutubeStatKeeper.Service.Models;

/// <summary>
/// 채널 통계의 하루 스냅숏 행입니다.
/// </summary>
public class ChannelStatsDaily : IDailyStats
{
    /// <summary>
    /// 대상 채널 ID를 가져오거나 설정합니다.
    /// </summary>
    public required string ChannelId { get; set; }

    /// <summary>
    /// 스냅숏 날짜(KST)를 가져오거나 설정합니다.
    /// </summary>
    public required DateOnly SnapshotDate { get; set; }

    /// <summary>
    /// 구독자 수를 가져오거나 설정합니다.
    /// </summary>
    public long? SubscriberCount { get; set; }

    /// <summary>
    /// 채널 전체 조회수를 가져오거나 설정합니다.
    /// </summary>
    public long? ViewCount { get; set; }

    /// <summary>
    /// 채널에 올라온 영상 수를 가져오거나 설정합니다.
    /// </summary>
    public long? VideoCount { get; set; }

    /// <summary>
    /// 이 행을 마지막으로 쓴 run의 ID를 가져오거나 설정합니다.
    /// </summary>
    public required int RunId { get; set; }

    /// <summary>
    /// 대상 채널을 가져오거나 설정합니다.
    /// </summary>
    public Channel? Channel { get; set; }

    /// <inheritdoc/>
    string IDailyStats.TrackedId => ChannelId;
}
