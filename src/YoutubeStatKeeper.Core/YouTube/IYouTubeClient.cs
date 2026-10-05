namespace YoutubeStatKeeper.Core.YouTube;

public interface IYouTubeClient
{
    Task<IReadOnlyList<VideoDto>> GetVideosAsync(IReadOnlyList<string> ids, CancellationToken ct = default);
    Task<IReadOnlyList<ChannelDto>> GetChannelsAsync(IReadOnlyList<string> ids, CancellationToken ct = default);
}
