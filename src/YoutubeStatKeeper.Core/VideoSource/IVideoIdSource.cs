namespace YoutubeStatKeeper.Core.VideoSource;

public interface IVideoIdSource
{
    Task<IReadOnlyList<string>> GetTrackedVideoIdsAsync(CancellationToken ct = default);
}
