using YoutubeStatKeeper.Core.Models;

namespace YoutubeStatKeeper.Service.Workers.Collection;

// 소스 이상 가드. 소스나 API 응답이 비정상적으로 줄었으면 반영하지 않는다.
// 그대로 반영하면 빠진 항목이 일제히 Untracked/Unavailable로 기록되고, 다음 정상 수집에서 다시 Available로 돌아와
// 상태 이력이 대량으로 오염된다. 지나간 날짜는 다시 수집할 수 없으므로 의심스러우면 기록하지 않는다.
public static class SnapshotValidator
{
    // 문제가 없으면 null, 중단해야 하면 사유를 반환한다.
    public static string? Validate(
        CollectionSnapshot snapshot,
        CollectionRun? previousSucceeded,
        double shrinkThreshold,
        bool allowShrink)
    {
        if (allowShrink)
            return null;

        if (snapshot.SourceIds.Count == 0)
            return "소스 ID가 0개입니다";

        if (previousSucceeded is null)
            return null;

        if (previousSucceeded.SourceCount is { } previousSource
            && snapshot.SourceIds.Count < previousSource * shrinkThreshold)
            return $"소스 ID가 직전 성공 run {previousSucceeded.Id}의 {previousSource}개에서 {snapshot.SourceIds.Count}개로 줄었습니다 (하한 {shrinkThreshold:P0})";

        // 소스는 정상인데 API가 대부분을 반환하지 않는 경우(대량 Unavailable)도 같은 기준으로 막는다.
        if (previousSucceeded.VideoCount > 0
            && snapshot.Videos.Count < previousSucceeded.VideoCount * shrinkThreshold)
            return $"API가 반환한 영상이 직전 성공 run {previousSucceeded.Id}의 {previousSucceeded.VideoCount}개에서 {snapshot.Videos.Count}개로 줄었습니다 (하한 {shrinkThreshold:P0})";

        return null;
    }
}
