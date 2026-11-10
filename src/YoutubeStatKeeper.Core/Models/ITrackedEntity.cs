namespace YoutubeStatKeeper.Core.Models;

/// <summary>
/// 수집 상태를 추적하는 대상(영상·채널)의 현재 상태 행이 공통으로 갖는 모양입니다.
/// 영상과 채널을 같은 규칙으로 반영하는 코드가 종류를 가리지 않고 다루는 데 씁니다.
/// </summary>
/// <typeparam name="TMetadata">대상의 메타데이터.</typeparam>
public interface ITrackedEntity<TMetadata>
{
    /// <summary>
    /// 대상의 YouTube ID를 가져옵니다.
    /// 구현은 명시적 인터페이스 멤버로 두므로 DB 컬럼에 매핑되지 않습니다. DB 쿼리 안에서는 쓸 수 없고, 읽어 온 행에만 씁니다.
    /// </summary>
    string Id { get; }

    /// <summary>
    /// 가장 최근에 수집한 메타데이터를 가져오거나 설정합니다.
    /// </summary>
    TMetadata Metadata { get; set; }

    /// <summary>
    /// 수집 상태를 가져오거나 설정합니다.
    /// </summary>
    CollectionStatus Status { get; set; }

    /// <summary>
    /// 이 행을 마지막으로 고친 UTC 시각을 가져오거나 설정합니다.
    /// </summary>
    DateTime UpdatedAt { get; set; }
}
