namespace YoutubeStatKeeper.Service.Models;

/// <summary>
/// 영상과 채널의 추적 상태입니다.
/// </summary>
public enum TrackingStatus
{
    /// <summary>
    /// API가 정상적으로 반환합니다.
    /// </summary>
    Available,

    /// <summary>
    /// 추적 중이지만 API가 반환하지 않습니다(삭제·비공개 등).
    /// </summary>
    Unavailable,

    /// <summary>
    /// 소스 목록에서 빠져 더 이상 추적하지 않습니다.
    /// </summary>
    Untracked
}
