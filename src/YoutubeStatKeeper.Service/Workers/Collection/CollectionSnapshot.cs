using YoutubeStatKeeper.Core.YouTube;

namespace YoutubeStatKeeper.Service.Workers.Collection;

/// <summary>
/// Fetch 단계의 결과인 수집 스냅숏입니다.
/// Apply는 이 스냅숏과 DB만으로 결정적으로 동작합니다.
/// </summary>
/// <param name="SourceIds">소스가 준 영상 ID(정규화됨).</param>
/// <param name="Videos">API가 반환한 영상.</param>
/// <param name="Channels">API가 반환한 채널.</param>
/// <param name="QuotaUnits">조회에 쓴 API 쿼터 유닛.</param>
public sealed record CollectionSnapshot(
    IReadOnlyList<string> SourceIds,
    IReadOnlyList<VideoDto> Videos,
    IReadOnlyList<ChannelDto> Channels,
    int QuotaUnits)
{
    /// <summary>
    /// 반환된 영상이 참조하는 채널 ID를 가져옵니다. 채널은 반환된 영상이 참조하는 동안만 추적합니다.
    /// </summary>
    public IReadOnlySet<string> ReferencedChannelIds => ChannelIdsOf(Videos).ToHashSet();

    /// <summary>
    /// 소스에는 있지만 API가 반환하지 않은 영상 ID를 가져옵니다.
    /// </summary>
    public IReadOnlyList<string> MissingVideoIds => SourceIds.Except(Videos.Select(v => v.VideoId)).ToList();

    /// <summary>
    /// 참조되었지만 API가 반환하지 않은 채널 ID를 가져옵니다.
    /// </summary>
    public IReadOnlyList<string> MissingChannelIds =>
        ReferencedChannelIds.Except(Channels.Select(c => c.ChannelId)).ToList();

    /// <summary>
    /// 영상들이 참조하는 채널 ID를 중복 없이 뽑습니다. 채널 ID가 빈 영상은 건너뜁니다.
    /// </summary>
    /// <param name="videos">채널 ID를 뽑을 영상.</param>
    /// <returns>처음 등장 순서대로의 채널 ID.</returns>
    internal static IEnumerable<string> ChannelIdsOf(IEnumerable<VideoDto> videos) =>
        videos.Select(v => v.Metadata.ChannelId).Where(id => string.IsNullOrEmpty(id) is false).Distinct();
}
