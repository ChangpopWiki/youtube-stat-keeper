namespace YoutubeStatKeeper.Core.Models;

/// <summary>
/// 변경 감지와 이력 기록의 단위가 되는 영상 메타데이터입니다.
/// 값 비교(record)로 변경 여부를 판단합니다.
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
    DateTime? ActualEndAt = null);
