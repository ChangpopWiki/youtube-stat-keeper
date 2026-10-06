using Microsoft.Extensions.Options;

namespace YoutubeStatKeeper.Core.VideoSource;

public class HttpVideoIdSource(HttpClient httpClient, IOptions<VideoSourceOptions> options) : IVideoIdSource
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
            .Split([',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => s.Length > 0)
            .ToList();
    }
}
