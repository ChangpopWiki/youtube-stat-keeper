using Microsoft.Extensions.Options;

namespace YoutubeStatKeeper.Core.VideoSource;

public class TextVideoIdSource(HttpClient httpClient, IOptions<VideoSourceOptions> options) : IVideoIdSource
{
    public async Task<IReadOnlyList<string>> GetTrackedVideoIdsAsync(CancellationToken ct = default)
    {
        using var response = await httpClient.GetAsync(options.Value.Url, ct);
        response.EnsureSuccessStatusCode();

        var content = await response.Content.ReadAsStringAsync(ct);
        return ParsePlainText(content);
    }

    internal static IReadOnlyList<string> ParsePlainText(string content)
    {
        return content
            .Split([',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }
}
