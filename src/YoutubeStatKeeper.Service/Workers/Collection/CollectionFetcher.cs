using Microsoft.Extensions.Logging;
using YoutubeStatKeeper.Core.VideoSource;
using YoutubeStatKeeper.Core.YouTube;

namespace YoutubeStatKeeper.Service.Workers.Collection;

// 네트워크만 다룬다. DB를 읽거나 쓰지 않는다.
public class CollectionFetcher(
    IVideoIdSource videoIdSource,
    IYouTubeClient youTubeClient,
    RetryPolicy retryPolicy,
    ILogger<CollectionFetcher> logger)
{
    // videos.list / channels.list의 요청당 최대 ID 수
    internal const int ApiBatchSize = 50;

    // 청크 재시도가 소진되면 예외로 끝낸다. 실패한 청크를 건너뛰면 그 항목들이 Unavailable로 잘못 기록된다.
    public async Task<CollectionSnapshot> FetchAsync(CancellationToken ct)
    {
        var (sourceIds, invalidIds) = VideoIds.Normalize(await videoIdSource.GetTrackedVideoIdsAsync(ct));
        if (invalidIds.Count > 0)
        {
            // 소량의 오타가 수집 전체를 막지 않도록 제외만 한다. 대량 불량은 SnapshotValidator가 잡는다.
            logger.LogWarning("형식이 맞지 않는 영상 ID {Count}개를 제외했습니다. 예: {Samples}",
                invalidIds.Count, string.Join(", ", invalidIds.Take(5)));
        }
        logger.LogInformation("추적 중인 영상 ID {Count}개를 가져왔습니다", sourceIds.Count);

        var quotaUnits = 0;

        var videos = new List<VideoDto>();
        foreach (var chunk in sourceIds.Chunk(ApiBatchSize))
        {
            videos.AddRange(await retryPolicy.ExecuteAsync(() => youTubeClient.GetVideosAsync(chunk, ct), ct));
            quotaUnits++;
        }

        var channelIds = ReferencedChannelIds(videos).ToList();
        var channels = new List<ChannelDto>();
        foreach (var chunk in channelIds.Chunk(ApiBatchSize))
        {
            channels.AddRange(await retryPolicy.ExecuteAsync(() => youTubeClient.GetChannelsAsync(chunk, ct), ct));
            quotaUnits++;
        }

        return new CollectionSnapshot(sourceIds, videos, channels, quotaUnits);
    }

    internal static IEnumerable<string> ReferencedChannelIds(IEnumerable<VideoDto> videos) =>
        videos.Select(v => v.ChannelId).Where(id => !string.IsNullOrEmpty(id)).Distinct();
}
