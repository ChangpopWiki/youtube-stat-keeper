namespace YoutubeStatKeeper.Service.Workers.Collection;

/// <summary>
/// 끝내려는 run이 이미 Running이 아니어서(다른 프로세스가 중단된 run으로 정리해서) 종료를 기록할 수 없을 때 던지는 예외입니다.
/// </summary>
/// <param name="runId">종료를 기록하지 못한 run의 ID.</param>
public class CollectionRunSupersededException(int runId)
    : Exception($"run {runId}는 더 이상 실행 중이 아니어서 종료를 기록할 수 없습니다. 다른 프로세스가 중단된 run으로 정리했습니다.");
