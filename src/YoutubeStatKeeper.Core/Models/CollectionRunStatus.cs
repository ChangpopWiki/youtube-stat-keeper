namespace YoutubeStatKeeper.Core.Models;

/// <summary>
/// 수집 run의 진행 상태입니다.
/// </summary>
public enum CollectionRunStatus
{
    /// <summary>
    /// 실행 중입니다.
    /// </summary>
    Running,

    /// <summary>
    /// 스냅숏을 모두 반영하고 끝났습니다.
    /// </summary>
    Succeeded,

    /// <summary>
    /// 오류로 끝났습니다. 변경분은 반영하지 않았습니다.
    /// </summary>
    Failed,

    /// <summary>
    /// 소스 이상 가드에 걸려 반영하지 않고 멈췄습니다.
    /// </summary>
    Aborted
}
