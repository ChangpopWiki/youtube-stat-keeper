namespace YoutubeStatKeeper.Service.Workers.Collection;

/// <summary>
/// 다른 프로세스(상주 서비스 또는 즉시 수집 CLI)의 run이 이미 Running이라 새 run을 시작할 수 없을 때 던지는 예외입니다.
/// </summary>
/// <param name="innerException">유니크 인덱스 위반을 알린 DB 예외.</param>
public class CollectionAlreadyRunningException(Exception innerException)
    : Exception("다른 수집이 이미 실행 중입니다.", innerException);
