namespace YoutubeStatKeeper.Core.Models;

/// <summary>
/// 수집 run을 시작한 계기입니다.
/// </summary>
public enum CollectionRunTrigger
{
    /// <summary>
    /// 상주 서비스의 일일 스케줄입니다.
    /// </summary>
    Scheduled,

    /// <summary>
    /// 즉시 수집 CLI입니다.
    /// </summary>
    Manual,

    /// <summary>
    /// 이전 설계에서 수집한 데이터를 옮기며 날짜별로 합성한 run입니다. 새로 시작할 수는 없습니다.
    /// </summary>
    Imported
}
