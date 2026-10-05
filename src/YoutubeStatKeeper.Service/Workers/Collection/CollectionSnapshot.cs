using YoutubeStatKeeper.Core.YouTube;

namespace YoutubeStatKeeper.Service.Workers.Collection;

// Fetch 단계의 결과. Apply는 이 스냅샷과 DB만으로 결정적으로 동작한다.
public sealed record CollectionSnapshot(
    IReadOnlyList<string> SourceIds,
    IReadOnlyList<VideoDto> Videos,
    IReadOnlyList<ChannelDto> Channels,
    int QuotaUnits);
