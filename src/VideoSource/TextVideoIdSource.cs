using Microsoft.Extensions.Options;

namespace YoutubeStatKeeper.Service.VideoSource;

/// <summary>
/// 콤마나 줄바꿈으로 나뉜 평문 목록에서 영상 ID를 읽는 소스입니다.
/// </summary>
/// <param name="httpClient">목록을 내려받을 HTTP 클라이언트.</param>
/// <param name="options">목록 URL을 담은 소스 설정.</param>
public class TextVideoIdSource(HttpClient httpClient, IOptions<VideoSourceOptions> options) : IVideoIdSource
{
    /// <summary>
    /// 설정된 URL에서 평문 목록을 내려받아 영상 ID로 나눕니다.
    /// </summary>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>목록에 적힌 영상 ID.</returns>
    public async Task<IReadOnlyList<string>> GetTrackedVideoIdsAsync(CancellationToken cancellationToken = default)
    {
        // 목록을 내려받습니다.
        using HttpResponseMessage response = await httpClient.GetAsync(options.Value.Url, cancellationToken);
        response.EnsureSuccessStatusCode();

        // 본문을 ID 목록으로 나눕니다.
        string content = await response.Content.ReadAsStringAsync(cancellationToken);
        return ParsePlainText(content);
    }

    /// <summary>
    /// 평문을 콤마와 줄바꿈 기준으로 나누고, 빈 항목은 버립니다.
    /// </summary>
    /// <param name="content">평문 목록.</param>
    /// <returns>앞뒤 공백을 지운 항목.</returns>
    internal static IReadOnlyList<string> ParsePlainText(string content)
    {
        return content
            .Split([',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }
}
