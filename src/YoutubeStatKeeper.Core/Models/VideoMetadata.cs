namespace YoutubeStatKeeper.Core.Models;

// 변경 감지와 이력 기록의 단위. 값 비교(record)로 변경 여부를 판단한다.
// Tags·RegionAllowed·RegionBlocked는 콤마로 이은 문자열이다(국가 코드는 정렬됨).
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
