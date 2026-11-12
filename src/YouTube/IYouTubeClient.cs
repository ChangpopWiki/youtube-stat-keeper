namespace YoutubeStatKeeper.Service.YouTube;

/// <summary>
/// YouTube Data API에서 영상과 채널 정보를 조회하는 클라이언트입니다.
/// </summary>
public interface IYouTubeClient
{
    /// <summary>
    /// 영상 정보를 한 번의 요청으로 조회합니다. 없거나 볼 수 없는 영상은 결과에서 빠집니다.
    /// </summary>
    /// <param name="ids">조회할 영상 ID(요청당 최대 50개).</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>API가 반환한 영상.</returns>
    Task<IReadOnlyList<VideoDto>> GetVideosAsync(IReadOnlyList<string> ids, CancellationToken cancellationToken = default);

    /// <summary>
    /// 채널 정보를 한 번의 요청으로 조회합니다. 없는 채널은 결과에서 빠집니다.
    /// </summary>
    /// <param name="ids">조회할 채널 ID(요청당 최대 50개).</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>API가 반환한 채널.</returns>
    Task<IReadOnlyList<ChannelDto>> GetChannelsAsync(IReadOnlyList<string> ids, CancellationToken cancellationToken = default);
}
