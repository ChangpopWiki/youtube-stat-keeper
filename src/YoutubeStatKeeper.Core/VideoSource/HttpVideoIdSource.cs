using Microsoft.Extensions.Options;

namespace YoutubeStatKeeper.Core.VideoSource;

public class HttpVideoIdSource : IVideoIdSource
{
    private readonly HttpClient _httpClient;
    private readonly string _url;

    public HttpVideoIdSource(HttpClient httpClient, IOptions<VideoSourceOptions> options)
    {
        _httpClient = httpClient;
        _url = options.Value.Url;
    }

    public async Task<IReadOnlyList<string>> GetTrackedVideoIdsAsync(CancellationToken ct = default)
    {
        using var response = await _httpClient.GetAsync(_url, ct);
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
