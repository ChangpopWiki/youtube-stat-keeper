namespace YoutubeStatKeeper.Service.Workers.Collection;

// 다른 프로세스(상주 서비스 또는 즉시 수집 CLI)의 run이 이미 Running이라 새 run을 시작할 수 없음.
public class CollectionAlreadyRunningException(Exception innerException)
    : Exception("다른 수집이 이미 실행 중입니다.", innerException);
