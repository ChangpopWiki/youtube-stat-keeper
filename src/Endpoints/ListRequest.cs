using Microsoft.AspNetCore.Http.HttpResults;
using YoutubeStatKeeper.Service.Models;

namespace YoutubeStatKeeper.Service.Endpoints;

/// <summary>
/// 목록 조회의 파라미터를 확인하는 도우미입니다.
/// </summary>
internal static class ListRequest
{
    /// <summary>
    /// 목록 요청에 limit가 없을 때 돌려줄 항목 수입니다.
    /// </summary>
    public const int DefaultLimit = 50;

    /// <summary>
    /// 목록 요청 하나로 돌려줄 수 있는 항목 수입니다.
    /// </summary>
    public const int MaxLimit = 100;

    /// <summary>
    /// 모르는 추적 상태를 거절할 때의 메시지입니다.
    /// </summary>
    public static string StatusMessage { get; } =
        $"status는 {string.Join(", ", Enum.GetNames<TrackingStatus>())} 중 하나여야 합니다.";

    /// <summary>
    /// 추적 상태 이름을 값으로 바꿉니다. 숫자나 콤마로 이은 이름까지 받아들이는 Enum.TryParse와 달리, 응답에 나오는 이름과 같은 값만 받습니다.
    /// </summary>
    /// <param name="name">추적 상태 이름.</param>
    /// <returns>추적 상태. 모르는 이름이면 null.</returns>
    public static TrackingStatus? ParseStatus(string name) =>
        Enum.GetNames<TrackingStatus>().Contains(name) ? Enum.Parse<TrackingStatus>(name) : null;

    /// <summary>
    /// 정렬한 항목에서 한 페이지를 고릅니다. limit와 offset은 범위 안으로 맞춥니다.
    /// </summary>
    /// <typeparam name="T">항목의 타입.</typeparam>
    /// <param name="sorted">정렬한 항목.</param>
    /// <param name="limit">돌려줄 항목 수. 없으면 <see cref="DefaultLimit"/>입니다.</param>
    /// <param name="offset">건너뛸 항목 수. 없으면 0입니다.</param>
    /// <returns>한 페이지의 항목.</returns>
    public static IQueryable<T> Page<T>(this IQueryable<T> sorted, int? limit, int? offset) => sorted
        .Skip(Math.Max(offset ?? 0, 0))
        .Take(Math.Clamp(limit ?? DefaultLimit, 1, MaxLimit));

    /// <summary>
    /// 파라미터 하나가 잘못되었다는 400 응답을 만듭니다.
    /// </summary>
    /// <param name="parameter">잘못된 파라미터 이름.</param>
    /// <param name="message">잘못된 이유.</param>
    /// <returns>400 응답.</returns>
    public static ValidationProblem Invalid(string parameter, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [parameter] = [message] });
}
