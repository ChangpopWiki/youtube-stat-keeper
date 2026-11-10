using Microsoft.Extensions.Logging;
using YoutubeStatKeeper.Core.VideoSource;
using YoutubeStatKeeper.Core.YouTube;

namespace YoutubeStatKeeper.Service.Workers.Collection;

/// <summary>
/// 소스와 YouTube API에서 수집 스냅숏을 가져오는 수집기입니다.
/// 네트워크만 다루며 DB를 읽거나 쓰지 않습니다.
/// </summary>
/// <param name="videoIdSource">추적할 영상 ID 소스.</param>
/// <param name="youTubeClient">YouTube API 클라이언트.</param>
/// <param name="retryPolicy">API 청크 호출의 재시도 정책.</param>
/// <param name="logger">로거.</param>
public class CollectionFetcher(
    IVideoIdSource videoIdSource,
    IYouTubeClient youTubeClient,
    RetryPolicy retryPolicy,
    ILogger<CollectionFetcher> logger)
{
    /// <summary>
    /// videos.list와 channels.list의 요청당 최대 ID 수입니다.
    /// </summary>
    internal const int ApiBatchSize = 50;

    // 형식이 맞지 않는 ID를 로그에 보여 줄 개수
    private const int InvalidIdSampleCount = 5;

    /// <summary>
    /// 소스에서 영상 ID를 읽고, 영상과 그 영상이 참조하는 채널을 API에서 조회합니다.
    /// 청크 재시도가 소진되면 예외로 끝냅니다. 실패한 청크를 건너뛰면 그 항목들이 Unavailable로 잘못 기록됩니다.
    /// </summary>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>수집 스냅숏.</returns>
    public async Task<CollectionSnapshot> FetchAsync(CancellationToken cancellationToken)
    {
        // 소스에서 영상 ID를 읽어 정규화합니다.
        var (sourceIds, invalidIds) = VideoIds.Normalize(await videoIdSource.GetTrackedVideoIdsAsync(cancellationToken));
        if (invalidIds.Count > 0)
        {
            // 소량의 오타가 수집 전체를 막지 않도록 제외만 합니다. 대량 불량은 SnapshotValidator가 잡습니다.
            logger.LogWarning("형식이 맞지 않는 영상 ID {Count}개를 제외했습니다. 예: {Samples}",
                invalidIds.Count, string.Join(", ", invalidIds.Take(InvalidIdSampleCount)));
        }
        logger.LogInformation("추적 중인 영상 ID {Count}개를 가져왔습니다", sourceIds.Count);

        // 요청 하나에 쿼터 1유닛이 듭니다.
        int quotaUnits = 0;

        // 영상을 청크별로 조회합니다.
        var videos = new List<VideoDto>();
        foreach (string[] chunk in sourceIds.Chunk(ApiBatchSize))
        {
            videos.AddRange(await retryPolicy.ExecuteAsync(
                () => youTubeClient.GetVideosAsync(chunk, cancellationToken), cancellationToken));
            quotaUnits++;
        }

        // 영상이 참조하는 채널을 청크별로 조회합니다.
        List<string> channelIds = CollectionSnapshot.ChannelIdsOf(videos).ToList();
        var channels = new List<ChannelDto>();
        foreach (string[] chunk in channelIds.Chunk(ApiBatchSize))
        {
            channels.AddRange(await retryPolicy.ExecuteAsync(
                () => youTubeClient.GetChannelsAsync(chunk, cancellationToken), cancellationToken));
            quotaUnits++;
        }

        return new CollectionSnapshot(sourceIds, videos, channels, quotaUnits);
    }
}
