using YoutubeStatKeeper.Core.Models;

namespace YoutubeStatKeeper.Service.Workers.Collection;

/// <summary>
/// 소스나 API 응답이 비정상적으로 줄었으면 반영하지 않게 하는 소스 이상 가드입니다.
/// 그대로 반영하면 빠진 항목이 일제히 Untracked/Unavailable로 기록되고, 다음 정상 수집에서 다시 Available로 돌아와
/// 상태 이력이 대량으로 오염됩니다. 지나간 날짜는 다시 수집할 수 없으므로 의심스러우면 기록하지 않습니다.
/// </summary>
public static class SnapshotValidator
{
    /// <summary>
    /// 스냅숏을 직전 성공 run과 비교해 반영해도 되는지 판단합니다.
    /// </summary>
    /// <param name="snapshot">이번 수집 스냅숏.</param>
    /// <param name="previousSucceeded">직전에 성공한 run. 없으면 null.</param>
    /// <param name="shrinkThreshold">직전 대비 허용하는 하한 비율.</param>
    /// <param name="allowShrink">True면 가드를 우회하고, false면 검사합니다.</param>
    /// <returns>문제가 없으면 null, 중단해야 하면 사유.</returns>
    public static string? Validate(
        CollectionSnapshot snapshot,
        CollectionRun? previousSucceeded,
        double shrinkThreshold,
        bool allowShrink)
    {
        // 우회를 요청했으면 검사하지 않습니다.
        if (allowShrink)
            return null;

        // 소스가 비었으면 중단합니다(모든 영상이 추적 제외로 기록되지 않도록).
        if (snapshot.SourceIds.Count == 0)
            return "소스 ID가 0개입니다";

        // 비교할 직전 run이 없으면 통과합니다.
        if (previousSucceeded is null)
            return null;

        // 소스 ID가 하한 아래로 줄었으면 중단합니다(대량 추적 제외를 막기 위해).
        if (previousSucceeded.SourceCount is { } previousSource
            && snapshot.SourceIds.Count < previousSource * shrinkThreshold)
            return $"소스 ID가 직전 성공 run {previousSucceeded.Id}의 {previousSource}개에서 {snapshot.SourceIds.Count}개로 줄었습니다 (하한 {shrinkThreshold:P0})";

        // 소스는 정상인데 API가 반환한 영상이 하한 아래로 줄었으면 중단합니다(대량 Unavailable을 같은 기준으로 막기 위해).
        if (previousSucceeded.VideoCount > 0
            && snapshot.Videos.Count < previousSucceeded.VideoCount * shrinkThreshold)
            return $"API가 반환한 영상이 직전 성공 run {previousSucceeded.Id}의 {previousSucceeded.VideoCount}개에서 {snapshot.Videos.Count}개로 줄었습니다 (하한 {shrinkThreshold:P0})";

        // 소스와 API 응답 모두 하한 아래로 줄지 않았으므로 반영해도 됩니다.
        return null;
    }
}
