using Microsoft.Extensions.Configuration;

namespace YoutubeStatKeeper.Core.VideoSource;

public class HttpVideoIdSource : IVideoIdSource
{
    private readonly HttpClient _httpClient;
    private readonly string _url;

    public HttpVideoIdSource(HttpClient httpClient, IConfiguration configuration)
    {
        _httpClient = httpClient;
        _url = configuration["VideoSource:Url"]
            ?? throw new InvalidOperationException("VideoSource:Url이 설정되지 않았습니다.");
    }

    public async Task<IReadOnlyList<string>> GetTrackedVideoIdsAsync(CancellationToken ct = default)
    {
        var response = await _httpClient.GetAsync(_url, ct);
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
