namespace YoutubeStatKeeper.Service.VideoSource;

/// <summary>
/// 추적할 영상 ID 목록을 외부에서 가져오는 소스입니다.
/// </summary>
public interface IVideoIdSource
{
    /// <summary>
    /// 추적할 영상 ID를 모두 가져옵니다. 형식 검증과 중복 제거는 하지 않습니다.
    /// </summary>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>소스가 준 그대로의 영상 ID 목록.</returns>
    Task<IReadOnlyList<string>> GetTrackedVideoIdsAsync(CancellationToken cancellationToken = default);
}
