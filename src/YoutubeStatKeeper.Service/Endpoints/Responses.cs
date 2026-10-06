using YoutubeStatKeeper.Core.Models;

namespace YoutubeStatKeeper.Service.Endpoints;

// API 응답 계약. 엔티티를 직접 노출하지 않아 내부 컬럼·내비게이션이 계약에 섞이지 않게 한다.
// 시각은 모두 UTC, 날짜(snapshotDate/recordedDate)는 KST 기준이다.

public sealed record VideoResponse(
    string VideoId,
    string Title,
    string ChannelId,
    string ChannelTitle,
    DateTime? PublishedAt,
    int DurationSeconds,
    IReadOnlyList<string> Tags,
    string? Description,
    string? CategoryId,
    string? PrivacyStatus,
    bool? Embeddable,
    bool? MadeForKids,
    IReadOnlyList<string>? RegionAllowed,
    IReadOnlyList<string>? RegionBlocked,
    bool? IsAgeRestricted,
    DateTime? ScheduledStartAt,
    DateTime? ActualStartAt,
    DateTime? ActualEndAt,
    long? ViewCount,
    long? LikeCount,
    long? CommentCount,
    CollectionStatus Status)
{
    public static VideoResponse From(Video v)
    {
        var m = v.Metadata;
        return new(
            v.VideoId, m.Title, m.ChannelId, m.ChannelTitle, m.PublishedAt, m.DurationSeconds,
            SplitList(m.Tags) ?? [], m.Description, m.CategoryId,
            m.PrivacyStatus, m.Embeddable, m.MadeForKids,
            SplitList(m.RegionAllowed), SplitList(m.RegionBlocked), m.IsAgeRestricted,
            m.ScheduledStartAt, m.ActualStartAt, m.ActualEndAt,
            v.ViewCount, v.LikeCount, v.CommentCount, v.Status);
    }

    // 저장 형식(콤마 연결)을 배열로 되돌린다. null은 "정보 없음"으로 유지한다.
    internal static IReadOnlyList<string>? SplitList(string? joined) =>
        joined?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

public sealed record VideoStatsResponse(
    DateOnly SnapshotDate,
    long? ViewCount,
    long? LikeCount,
    long? CommentCount,
    int RunId)
{
    public static VideoStatsResponse From(VideoStatsDaily s) =>
        new(s.SnapshotDate, s.ViewCount, s.LikeCount, s.CommentCount, s.RunId);
}

public sealed record VideoMetadataResponse(
    DateOnly RecordedDate,
    int RunId,
    string Title,
    string ChannelId,
    string ChannelTitle,
    DateTime? PublishedAt,
    int DurationSeconds,
    IReadOnlyList<string> Tags,
    string? Description,
    string? CategoryId,
    string? PrivacyStatus,
    bool? Embeddable,
    bool? MadeForKids,
    IReadOnlyList<string>? RegionAllowed,
    IReadOnlyList<string>? RegionBlocked,
    bool? IsAgeRestricted,
    DateTime? ScheduledStartAt,
    DateTime? ActualStartAt,
    DateTime? ActualEndAt)
{
    public static VideoMetadataResponse From(VideoMetadataHistory h)
    {
        var m = h.Metadata;
        return new(
            h.RecordedDate, h.RunId, m.Title, m.ChannelId, m.ChannelTitle, m.PublishedAt, m.DurationSeconds,
            VideoResponse.SplitList(m.Tags) ?? [], m.Description, m.CategoryId,
            m.PrivacyStatus, m.Embeddable, m.MadeForKids,
            VideoResponse.SplitList(m.RegionAllowed), VideoResponse.SplitList(m.RegionBlocked), m.IsAgeRestricted,
            m.ScheduledStartAt, m.ActualStartAt, m.ActualEndAt);
    }
}

public sealed record ChannelResponse(
    string ChannelId,
    string Title,
    string? Description,
    string? CustomUrl,
    DateTime? PublishedAt,
    long? SubscriberCount,
    bool? HiddenSubscriberCount,
    long? ViewCount,
    long? VideoCount,
    CollectionStatus Status)
{
    public static ChannelResponse From(Channel c) => new(
        c.ChannelId, c.Metadata.Title, c.Metadata.Description, c.Metadata.CustomUrl, c.Metadata.PublishedAt,
        c.SubscriberCount, c.HiddenSubscriberCount, c.ViewCount, c.VideoCount, c.Status);
}

public sealed record ChannelStatsResponse(
    DateOnly SnapshotDate,
    long? SubscriberCount,
    long? ViewCount,
    long? VideoCount,
    int RunId)
{
    public static ChannelStatsResponse From(ChannelStatsDaily s) =>
        new(s.SnapshotDate, s.SubscriberCount, s.ViewCount, s.VideoCount, s.RunId);
}

public sealed record ChannelMetadataResponse(
    DateOnly RecordedDate,
    int RunId,
    string Title,
    string? Description,
    string? CustomUrl,
    DateTime? PublishedAt)
{
    public static ChannelMetadataResponse From(ChannelMetadataHistory h) =>
        new(h.RecordedDate, h.RunId, h.Metadata.Title, h.Metadata.Description, h.Metadata.CustomUrl, h.Metadata.PublishedAt);
}

public sealed record StatusHistoryResponse(
    DateOnly RecordedDate,
    CollectionStatus Status,
    int RunId)
{
    public static StatusHistoryResponse From(VideoStatusHistory h) => new(h.RecordedDate, h.Status, h.RunId);
    public static StatusHistoryResponse From(ChannelStatusHistory h) => new(h.RecordedDate, h.Status, h.RunId);
}

public sealed record CollectionRunResponse(
    int Id,
    DateOnly SnapshotDate,
    CollectionRunTrigger Trigger,
    CollectionRunStatus Status,
    DateTime StartedAt,
    DateTime? FinishedAt,
    string? Error,
    int? SourceCount,
    int VideoCount,
    int NewVideoCount,
    int VideoMetadataChangeCount,
    int ChannelCount,
    int NewChannelCount,
    int ChannelMetadataChangeCount,
    int UnavailableTransitionCount,
    int UntrackedTransitionCount,
    int QuotaUnits)
{
    public static CollectionRunResponse From(CollectionRun r) => new(
        r.Id, r.SnapshotDate, r.Trigger, r.Status, r.StartedAt, r.FinishedAt, r.Error, r.SourceCount,
        r.VideoCount, r.NewVideoCount, r.VideoMetadataChangeCount,
        r.ChannelCount, r.NewChannelCount, r.ChannelMetadataChangeCount,
        r.UnavailableTransitionCount, r.UntrackedTransitionCount, r.QuotaUnits);
}
