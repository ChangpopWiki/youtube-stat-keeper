namespace YoutubeStatKeeper.Service.Models;

/// <summary>
/// 변경 감지와 이력 기록의 단위가 되는 영상 메타데이터입니다.
/// 값 비교(record)로 변경 여부를 판단합니다.
/// 목록인 값(태그, 국가 코드)은 값 비교가 되도록 콤마로 이은 문자열 하나로 담으며, 그 형식은 이 타입의 메서드로만 만들고 읽습니다.
/// </summary>
/// <param name="Title">영상 제목.</param>
/// <param name="ChannelId">영상을 올린 채널 ID.</param>
/// <param name="ChannelTitle">영상을 올린 채널 제목.</param>
/// <param name="PublishedAt">게시한 UTC 시각.</param>
/// <param name="DurationSeconds">영상 길이(초).</param>
/// <param name="Tags">콤마로 이은 태그 목록.</param>
/// <param name="Description">영상 설명.</param>
/// <param name="CategoryId">YouTube 카테고리 ID.</param>
/// <param name="PrivacyStatus">공개 상태(public, unlisted 등).</param>
/// <param name="Embeddable">True면 다른 사이트에 삽입할 수 있고, false면 삽입할 수 없습니다.</param>
/// <param name="MadeForKids">True면 아동용으로 지정된 영상이고, false면 아닙니다.</param>
/// <param name="RegionAllowed">콤마로 이은 시청 허용 국가 코드(정렬됨).</param>
/// <param name="RegionBlocked">콤마로 이은 시청 차단 국가 코드(정렬됨).</param>
/// <param name="IsAgeRestricted">True면 연령 제한 영상이고, false면 아닙니다.</param>
/// <param name="ScheduledStartAt">라이브 예정 시작 UTC 시각.</param>
/// <param name="ActualStartAt">라이브 실제 시작 UTC 시각.</param>
/// <param name="ActualEndAt">라이브 실제 종료 UTC 시각.</param>
public sealed record VideoMetadata(
    string Title,
    string ChannelId,
    string ChannelTitle,
    DateTime? PublishedAt,
    int DurationSeconds,
    string? Tags = null,
    string? Description = null,
    string? CategoryId = null,
    string? PrivacyStatus = null,
    bool? Embeddable = null,
    bool? MadeForKids = null,
    string? RegionAllowed = null,
    string? RegionBlocked = null,
    bool? IsAgeRestricted = null,
    DateTime? ScheduledStartAt = null,
    DateTime? ActualStartAt = null,
    DateTime? ActualEndAt = null)
{
    // 목록을 문자열 하나로 이을 때 쓰는 구분자
    private const char ListSeparator = ',';

    /// <summary>
    /// 태그 목록을 저장 형식으로 잇습니다. 순서는 API가 준 그대로 둡니다.
    /// </summary>
    /// <param name="tags">태그 목록.</param>
    /// <returns>콤마로 이은 문자열. 목록이 없으면 null.</returns>
    public static string? JoinTags(IEnumerable<string>? tags) =>
        tags is null ? null : string.Join(ListSeparator, tags);

    /// <summary>
    /// 국가 코드 목록을 정렬해 저장 형식으로 잇습니다.
    /// API가 순서만 바꿔 돌려줘도 메타데이터 변경으로 잡히지 않게 정렬합니다.
    /// </summary>
    /// <param name="regions">국가 코드 목록.</param>
    /// <returns>정렬해 콤마로 이은 문자열. 목록이 없으면 null.</returns>
    public static string? JoinRegions(IEnumerable<string>? regions) =>
        regions is null ? null : string.Join(ListSeparator, regions.Order(StringComparer.Ordinal));

    /// <summary>
    /// 태그를 목록으로 읽습니다.
    /// </summary>
    /// <returns>태그 목록. 태그가 없으면 빈 목록.</returns>
    public IReadOnlyList<string> GetTags() => SplitList(Tags) ?? [];

    /// <summary>
    /// 시청 허용 국가 코드를 목록으로 읽습니다.
    /// </summary>
    /// <returns>국가 코드 목록. 정보가 없으면 null.</returns>
    public IReadOnlyList<string>? GetRegionAllowed() => SplitList(RegionAllowed);

    /// <summary>
    /// 시청 차단 국가 코드를 목록으로 읽습니다.
    /// </summary>
    /// <returns>국가 코드 목록. 정보가 없으면 null.</returns>
    public IReadOnlyList<string>? GetRegionBlocked() => SplitList(RegionBlocked);

    /// <summary>
    /// 저장 형식의 문자열을 목록으로 되돌립니다. null은 "정보 없음"으로 유지합니다.
    /// </summary>
    /// <param name="joined">콤마로 이은 문자열.</param>
    /// <returns>나눈 목록. 입력이 null이면 null.</returns>
    private static IReadOnlyList<string>? SplitList(string? joined) =>
        joined?.Split(ListSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
