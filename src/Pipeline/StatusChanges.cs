namespace YoutubeStatKeeper.Service.Pipeline;

/// <summary>
/// 영상이나 채널의 추적 상태를 정한 결과 집계입니다.
/// </summary>
/// <param name="UnavailableCount">Unavailable로 바뀐 대상 수.</param>
/// <param name="UntrackedCount">Untracked로 바뀐 대상 수.</param>
public sealed record StatusChanges(int UnavailableCount, int UntrackedCount);
