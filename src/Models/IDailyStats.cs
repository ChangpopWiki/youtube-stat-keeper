namespace YoutubeStatKeeper.Service.Models;

/// <summary>
/// 추적 대상(영상·채널) 통계의 하루 스냅숏 행이 공통으로 갖는 모양입니다.
/// </summary>
public interface IDailyStats
{
    /// <summary>
    /// 이 통계가 속한 대상의 YouTube ID를 가져옵니다.
    /// 구현은 명시적 인터페이스 멤버로 두므로 DB 컬럼에 매핑되지 않습니다. DB 쿼리 안에서는 쓸 수 없고, 읽어 온 행에만 씁니다.
    /// </summary>
    string TrackedId { get; }

    /// <summary>
    /// 스냅숏 날짜(KST)를 가져오거나 설정합니다.
    /// </summary>
    DateOnly SnapshotDate { get; set; }

    /// <summary>
    /// 이 행을 마지막으로 쓴 run의 ID를 가져오거나 설정합니다.
    /// </summary>
    int RunId { get; set; }
}
