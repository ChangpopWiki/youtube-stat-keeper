using YoutubeStatKeeper.Service.Models;

namespace YoutubeStatKeeper.Service.YouTube;

/// <summary>
/// YouTube channels.list 응답에서 필요한 값만 옮긴 채널 데이터입니다.
/// </summary>
/// <param name="ChannelId">채널 ID.</param>
/// <param name="Metadata">채널 메타데이터.</param>
/// <param name="SubscriberCount">구독자 수.</param>
/// <param name="ViewCount">채널 전체 조회수.</param>
/// <param name="VideoCount">채널에 올라온 영상 수.</param>
/// <param name="HiddenSubscriberCount">True면 구독자 수를 숨긴 채널이고, false면 공개한 채널입니다.</param>
public record ChannelDto(
    string ChannelId,
    ChannelMetadata Metadata,
    long? SubscriberCount,
    long? ViewCount,
    long? VideoCount,
    bool? HiddenSubscriberCount = null) : IYouTubeResource<ChannelMetadata>
{
    /// <inheritdoc/>
    string IYouTubeResource<ChannelMetadata>.Id => ChannelId;
}
