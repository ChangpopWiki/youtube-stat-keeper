using System.Linq.Expressions;

namespace YoutubeStatKeeper.Service.Endpoints;

/// <summary>
/// 목록 조회의 정렬 규칙을 적용하는 도우미입니다.
/// </summary>
internal static class ListSort
{
    /// <summary>
    /// sort 값을 방향과 기준으로 나눕니다.
    /// </summary>
    /// <param name="sort">정렬 기준. 앞에 -가 붙으면 내림차순입니다.</param>
    /// <returns>기준 이름과, 내림차순이면 true, 오름차순이면 false인 방향.</returns>
    public static (string Key, bool IsDescending) Parse(string sort) =>
        sort.StartsWith('-') ? (sort[1..], true) : (sort, false);

    /// <summary>
    /// 정렬 기준마다 내림차순과 오름차순의 sort 값을 만듭니다.
    /// </summary>
    /// <param name="keys">정렬 기준.</param>
    /// <returns>요청에 쓸 수 있는 sort 값.</returns>
    public static IEnumerable<string> Choices(IEnumerable<string> keys) => keys.SelectMany(key => new[] { $"-{key}", key });

    /// <summary>
    /// 모르는 정렬 기준을 거절할 때의 메시지를 만듭니다.
    /// </summary>
    /// <param name="keys">정렬 기준.</param>
    /// <returns>쓸 수 있는 정렬 기준을 알리는 메시지.</returns>
    public static string Message(IEnumerable<string> keys) =>
        $"sort는 {string.Join(", ", keys)} 중 하나여야 하며, 앞에 -를 붙이면 내림차순입니다.";

    /// <summary>
    /// 값이 있는 항목을 먼저 정렬하고, 값이 같으면 ID순으로 놓습니다. 값이 없는 항목은 방향과 관계없이 맨 뒤에 둡니다.
    /// 같은 값끼리의 순서가 요청마다 달라지면 페이지 사이에 항목이 겹치거나 빠지기 때문입니다.
    /// </summary>
    /// <typeparam name="T">정렬할 항목의 타입.</typeparam>
    /// <typeparam name="TKey">정렬할 값의 타입.</typeparam>
    /// <param name="items">정렬할 항목.</param>
    /// <param name="isMissing">정렬할 값이 없는지 확인하는 식.</param>
    /// <param name="key">정렬할 값을 고르는 식.</param>
    /// <param name="id">항목의 ID를 고르는 식.</param>
    /// <param name="isDescending">True면 내림차순, false면 오름차순으로 정렬합니다.</param>
    /// <returns>정렬한 항목.</returns>
    public static IQueryable<T> Sort<T, TKey>(
        this IQueryable<T> items,
        Expression<Func<T, bool>> isMissing,
        Expression<Func<T, TKey>> key,
        Expression<Func<T, string>> id,
        bool isDescending)
    {
        IOrderedQueryable<T> presentFirst = items.OrderBy(isMissing);
        IOrderedQueryable<T> sorted = isDescending ? presentFirst.ThenByDescending(key) : presentFirst.ThenBy(key);
        return sorted.ThenBy(id);
    }
}
