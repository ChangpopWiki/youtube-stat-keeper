namespace YoutubeStatKeeper.Service.Models;

/// <summary>
/// 성공한 run마다 채널 하나에 한 행씩 남기는 통계 이력 행입니다. 한 번 쓴 행은 바꾸지 않습니다.
/// </summary>
public class ChannelStatsHistory
{
    /// <summary>
    /// 대상 채널 ID를 가져오거나 설정합니다.
    /// </summary>
    public required string ChannelId { get; set; }

    /// <summary>
    /// 이 통계를 수집한 run의 ID를 가져오거나 설정합니다.
    /// </summary>
    public required int RunId { get; set; }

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
    /// 대상 채널을 가져오거나 설정합니다.
    /// </summary>
    public Channel? Channel { get; set; }
}
