using YoutubeStatKeeper.Core.YouTube;

namespace YoutubeStatKeeper.Service.Workers.Collection;

// Fetch 단계의 결과. Apply는 이 스냅샷과 DB만으로 결정적으로 동작한다.
public sealed record CollectionSnapshot(
    IReadOnlyList<string> SourceIds,
    IReadOnlyList<VideoDto> Videos,
    IReadOnlyList<ChannelDto> Channels,
    int QuotaUnits)
{
    // 채널은 반환된 영상이 참조하는 동안만 추적한다.
    public IReadOnlySet<string> ReferencedChannelIds => ChannelIdsOf(Videos).ToHashSet();

    // 소스에는 있지만 API가 반환하지 않은 영상
    public IReadOnlyList<string> MissingVideoIds => SourceIds.Except(Videos.Select(v => v.VideoId)).ToList();

    // 참조되었지만 API가 반환하지 않은 채널
    public IReadOnlyList<string> MissingChannelIds =>
        ReferencedChannelIds.Except(Channels.Select(c => c.ChannelId)).ToList();

    internal static IEnumerable<string> ChannelIdsOf(IEnumerable<VideoDto> videos) =>
        videos.Select(v => v.Metadata.ChannelId).Where(id => !string.IsNullOrEmpty(id)).Distinct();
}
