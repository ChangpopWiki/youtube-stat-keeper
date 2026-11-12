using YoutubeStatKeeper.Service.Models;
using YoutubeStatKeeper.Service.YouTube;

namespace YoutubeStatKeeper.Service.Pipeline;

/// <summary>
/// Fetch 단계가 소스와 YouTube API에서 모아 온 수집 결과입니다.
/// Apply는 이 수집 결과와 DB만으로 결정적으로 동작합니다.
/// </summary>
/// <param name="SourceIds">소스가 준 영상 ID(정규화됨).</param>
/// <param name="Videos">API가 반환한 영상.</param>
/// <param name="Channels">API가 반환한 채널.</param>
/// <param name="QuotaUnits">조회에 쓴 API 쿼터 유닛.</param>
public sealed record FetchResult(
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
    /// 이번 수집으로 추적 상태가 정해진 영상의 ID별 상태를 가져옵니다.
    /// 소스에 있는 영상만 담기며, 반환되었으면 Available, 아니면 Unavailable입니다. 여기에 없는 영상은 Untracked가 됩니다.
    /// </summary>
    public IReadOnlyDictionary<string, TrackingStatus> VideoStatuses =>
        StatusesOf(SourceIds, Videos.Select(v => v.VideoId));

    /// <summary>
    /// 이번 수집으로 추적 상태가 정해진 채널의 ID별 상태를 가져옵니다.
    /// 참조된 채널만 담기며, 반환되었으면 Available, 아니면 Unavailable입니다. 여기에 없는 채널은 Untracked가 됩니다.
    /// </summary>
    public IReadOnlyDictionary<string, TrackingStatus> ChannelStatuses =>
        StatusesOf(ReferencedChannelIds, Channels.Select(c => c.ChannelId));

    /// <summary>
    /// 영상들이 참조하는 채널 ID를 중복 없이 뽑습니다. 채널 ID가 빈 영상은 건너뜁니다.
    /// </summary>
    /// <param name="videos">채널 ID를 뽑을 영상.</param>
    /// <returns>처음 등장 순서대로의 채널 ID.</returns>
    internal static IEnumerable<string> ChannelIdsOf(IEnumerable<VideoDto> videos) =>
        videos.Select(v => v.Metadata.ChannelId).Where(id => string.IsNullOrEmpty(id) is false).Distinct();

    /// <summary>
    /// 추적할 대상마다 API가 반환했는지에 따라 Available 또는 Unavailable을 정합니다.
    /// </summary>
    /// <param name="trackedIds">이번에 추적할 대상 ID.</param>
    /// <param name="returnedIds">API가 반환한 대상 ID.</param>
    /// <returns>대상 ID별 추적 상태.</returns>
    private static Dictionary<string, TrackingStatus> StatusesOf(IEnumerable<string> trackedIds, IEnumerable<string> returnedIds)
    {
        HashSet<string> returned = returnedIds.ToHashSet();
        return trackedIds.Distinct().ToDictionary(
            id => id, id => returned.Contains(id) ? TrackingStatus.Available : TrackingStatus.Unavailable);
    }
}
