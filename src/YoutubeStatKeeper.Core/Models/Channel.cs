namespace YoutubeStatKeeper.Core.Models;

/// <summary>
/// 추적 중인 채널의 최신 메타데이터와 통계를 담는 엔티티입니다.
/// </summary>
public class Channel : ITrackedEntity<ChannelMetadata>
{
    /// <summary>
    /// YouTube 채널 ID를 가져오거나 설정합니다.
    /// </summary>
    public required string ChannelId { get; set; }

    /// <summary>
    /// 가장 최근에 수집한 채널 메타데이터를 가져오거나 설정합니다.
    /// </summary>
    public required ChannelMetadata Metadata { get; set; }

    /// <summary>
    /// 구독자 수를 가져오거나 설정합니다. API가 값을 주지 않으면 null입니다.
    /// </summary>
    public long? SubscriberCount { get; set; }

    /// <summary>
    /// 채널이 구독자 수를 숨겼는지를 가져오거나 설정합니다. API가 값을 주지 않으면 null입니다.
    /// </summary>
    public bool? HiddenSubscriberCount { get; set; }

    /// <summary>
    /// 채널 전체 조회수를 가져오거나 설정합니다.
    /// </summary>
    public long? ViewCount { get; set; }

    /// <summary>
    /// 채널에 올라온 영상 수를 가져오거나 설정합니다.
    /// </summary>
    public long? VideoCount { get; set; }

    /// <summary>
    /// 수집 상태를 가져오거나 설정합니다.
    /// </summary>
    public CollectionStatus Status { get; set; } = CollectionStatus.Available;

    /// <summary>
    /// 이 행을 마지막으로 고친 UTC 시각을 가져오거나 설정합니다.
    /// </summary>
    public DateTime UpdatedAt { get; set; }

    /// <inheritdoc/>
    string ITrackedEntity<ChannelMetadata>.Id => ChannelId;
}
