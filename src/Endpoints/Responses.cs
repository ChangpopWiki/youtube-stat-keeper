using System.Linq.Expressions;
using YoutubeStatKeeper.Service.Models;

namespace YoutubeStatKeeper.Service.Endpoints;

// API 응답 계약. 엔티티를 직접 노출하지 않아 내부 컬럼·내비게이션이 계약에 섞이지 않게 합니다.
// 시각은 모두 UTC, 날짜(recordedDate)는 KST 기준입니다.

/// <summary>
/// GET /videos/{videoId}의 응답 본문인 영상 정보입니다.
/// </summary>
/// <param name="VideoId">영상 ID.</param>
/// <param name="Title">영상 제목.</param>
/// <param name="ChannelId">영상을 올린 채널 ID.</param>
/// <param name="ChannelTitle">영상을 올린 채널 제목.</param>
/// <param name="PublishedAt">게시한 UTC 시각.</param>
/// <param name="DurationSeconds">영상 길이(초).</param>
/// <param name="Tags">태그 목록. 없으면 빈 목록.</param>
/// <param name="Description">영상 설명.</param>
/// <param name="CategoryId">YouTube 카테고리 ID.</param>
/// <param name="PrivacyStatus">공개 상태.</param>
/// <param name="Embeddable">True면 다른 사이트에 삽입할 수 있고, false면 삽입할 수 없습니다.</param>
/// <param name="MadeForKids">True면 아동용으로 지정된 영상이고, false면 아닙니다.</param>
/// <param name="RegionAllowed">시청 허용 국가 코드. 정보가 없으면 null.</param>
/// <param name="RegionBlocked">시청 차단 국가 코드. 정보가 없으면 null.</param>
/// <param name="IsAgeRestricted">True면 연령 제한 영상이고, false면 아닙니다.</param>
/// <param name="ScheduledStartAt">라이브 예정 시작 UTC 시각.</param>
/// <param name="ActualStartAt">라이브 실제 시작 UTC 시각.</param>
/// <param name="ActualEndAt">라이브 실제 종료 UTC 시각.</param>
/// <param name="ThumbnailUrl">실제로 있는 가장 큰 썸네일의 URL. 아직 수집하지 않았으면 null.</param>
/// <param name="ViewCount">조회수.</param>
/// <param name="LikeCount">좋아요 수.</param>
/// <param name="CommentCount">댓글 수.</param>
/// <param name="Status">추적 상태.</param>
/// <param name="StatusSince">지금 추적 상태를 처음 기록한 run의 시작 UTC 시각. 상태 이력이 없으면 null.</param>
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
    string? ThumbnailUrl,
    long? ViewCount,
    long? LikeCount,
    long? CommentCount,
    TrackingStatus Status,
    DateTime? StatusSince)
{
    /// <summary>
    /// 영상 엔티티를 응답으로 바꿉니다.
    /// </summary>
    /// <param name="video">영상 엔티티.</param>
    /// <param name="statusSince">지금 추적 상태를 처음 기록한 run의 시작 UTC 시각.</param>
    /// <returns>영상 응답.</returns>
    public static VideoResponse From(Video video, DateTime? statusSince)
    {
        VideoMetadata metadata = video.Metadata;
        return new(
            video.VideoId, metadata.Title, metadata.ChannelId, metadata.ChannelTitle,
            metadata.PublishedAt, metadata.DurationSeconds,
            metadata.GetTags(), metadata.Description, metadata.CategoryId,
            metadata.PrivacyStatus, metadata.Embeddable, metadata.MadeForKids,
            metadata.GetRegionAllowed(), metadata.GetRegionBlocked(), metadata.IsAgeRestricted,
            metadata.ScheduledStartAt, metadata.ActualStartAt, metadata.ActualEndAt,
            video.ThumbnailUrl, video.ViewCount, video.LikeCount, video.CommentCount, video.Status, statusSince);
    }
}

/// <summary>
/// GET /videos의 응답 본문인 영상 목록입니다.
/// </summary>
/// <param name="RunId">마지막으로 성공한 run의 ID. 없으면 null.</param>
/// <param name="CollectedAt">마지막으로 성공한 run의 시작 UTC 시각. 없으면 null.</param>
/// <param name="Total">페이지로 나누기 전, 조건에 맞는 영상 수.</param>
/// <param name="Items">영상 목록.</param>
/// <param name="Missing">ids로 요청했지만 기록이 없는 영상 ID. ids 없이 요청했으면 빈 목록.</param>
public sealed record VideoListResponse(
    int? RunId,
    DateTime? CollectedAt,
    int Total,
    IReadOnlyList<VideoSummaryResponse> Items,
    IReadOnlyList<string> Missing);

/// <summary>
/// GET /videos의 항목인 영상 요약입니다. 설명과 태그 같은 나머지 메타데이터는 GET /videos/{videoId}에만 담습니다.
/// </summary>
/// <param name="VideoId">영상 ID.</param>
/// <param name="Title">영상 제목.</param>
/// <param name="ChannelId">영상을 올린 채널 ID.</param>
/// <param name="ChannelTitle">영상을 올린 채널 제목.</param>
/// <param name="PublishedAt">게시한 UTC 시각.</param>
/// <param name="DurationSeconds">영상 길이(초).</param>
/// <param name="PrivacyStatus">공개 상태.</param>
/// <param name="ViewCount">조회수.</param>
/// <param name="LikeCount">좋아요 수.</param>
/// <param name="CommentCount">댓글 수.</param>
/// <param name="Status">추적 상태.</param>
/// <param name="StatusSince">지금 추적 상태를 처음 기록한 run의 시작 UTC 시각. 상태 이력이 없으면 null.</param>
public sealed record VideoSummaryResponse(
    string VideoId,
    string Title,
    string ChannelId,
    string ChannelTitle,
    DateTime? PublishedAt,
    int DurationSeconds,
    string? PrivacyStatus,
    long? ViewCount,
    long? LikeCount,
    long? CommentCount,
    TrackingStatus Status,
    DateTime? StatusSince)
{
    /// <summary>
    /// 영상 조회 결과를 요약으로 바꾸는 식을 가져옵니다. 쿼리에 넣어 요약에 쓰는 컬럼만 읽습니다.
    /// </summary>
    internal static Expression<Func<VideoRow, VideoSummaryResponse>> FromRow { get; } = x => new(
        x.Video.VideoId, x.Video.Metadata.Title, x.Video.Metadata.ChannelId, x.Video.Metadata.ChannelTitle,
        x.Video.Metadata.PublishedAt, x.Video.Metadata.DurationSeconds, x.Video.Metadata.PrivacyStatus,
        x.Video.ViewCount, x.Video.LikeCount, x.Video.CommentCount, x.Video.Status, x.StatusSince);
}

/// <summary>
/// GET /videos/{videoId}/history의 항목인 run 하나의 영상 통계입니다.
/// </summary>
/// <param name="CollectedAt">이 통계를 수집한 run의 시작 UTC 시각.</param>
/// <param name="ViewCount">조회수.</param>
/// <param name="LikeCount">좋아요 수.</param>
/// <param name="CommentCount">댓글 수.</param>
/// <param name="RunId">이 통계를 수집한 run의 ID.</param>
public sealed record VideoStatsResponse(
    DateTime CollectedAt,
    long? ViewCount,
    long? LikeCount,
    long? CommentCount,
    int RunId)
{
    /// <summary>
    /// 영상 통계 이력 엔티티를 응답으로 바꿉니다.
    /// </summary>
    /// <param name="stats">영상 통계 이력 엔티티.</param>
    /// <param name="collectedAt">그 통계를 수집한 run의 시작 UTC 시각.</param>
    /// <returns>영상 통계 응답.</returns>
    public static VideoStatsResponse From(VideoStatsHistory stats, DateTime collectedAt) =>
        new(collectedAt, stats.ViewCount, stats.LikeCount, stats.CommentCount, stats.RunId);
}

/// <summary>
/// GET /videos/{videoId}/metadata-history의 항목인 영상 메타데이터 이력입니다.
/// </summary>
/// <param name="RecordedDate">기록한 날짜(KST).</param>
/// <param name="RunId">이 이력을 남긴 run의 ID.</param>
/// <param name="Title">영상 제목.</param>
/// <param name="ChannelId">영상을 올린 채널 ID.</param>
/// <param name="ChannelTitle">영상을 올린 채널 제목.</param>
/// <param name="PublishedAt">게시한 UTC 시각.</param>
/// <param name="DurationSeconds">영상 길이(초).</param>
/// <param name="Tags">태그 목록. 없으면 빈 목록.</param>
/// <param name="Description">영상 설명.</param>
/// <param name="CategoryId">YouTube 카테고리 ID.</param>
/// <param name="PrivacyStatus">공개 상태.</param>
/// <param name="Embeddable">True면 다른 사이트에 삽입할 수 있고, false면 삽입할 수 없습니다.</param>
/// <param name="MadeForKids">True면 아동용으로 지정된 영상이고, false면 아닙니다.</param>
/// <param name="RegionAllowed">시청 허용 국가 코드. 정보가 없으면 null.</param>
/// <param name="RegionBlocked">시청 차단 국가 코드. 정보가 없으면 null.</param>
/// <param name="IsAgeRestricted">True면 연령 제한 영상이고, false면 아닙니다.</param>
/// <param name="ScheduledStartAt">라이브 예정 시작 UTC 시각.</param>
/// <param name="ActualStartAt">라이브 실제 시작 UTC 시각.</param>
/// <param name="ActualEndAt">라이브 실제 종료 UTC 시각.</param>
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
    /// <summary>
    /// 영상 메타데이터 이력 엔티티를 응답으로 바꿉니다.
    /// </summary>
    /// <param name="history">영상 메타데이터 이력 엔티티.</param>
    /// <returns>영상 메타데이터 이력 응답.</returns>
    public static VideoMetadataResponse From(VideoMetadataHistory history)
    {
        VideoMetadata metadata = history.Metadata;
        return new(
            history.RecordedDate, history.RunId, metadata.Title, metadata.ChannelId, metadata.ChannelTitle,
            metadata.PublishedAt, metadata.DurationSeconds,
            metadata.GetTags(), metadata.Description, metadata.CategoryId,
            metadata.PrivacyStatus, metadata.Embeddable, metadata.MadeForKids,
            metadata.GetRegionAllowed(), metadata.GetRegionBlocked(), metadata.IsAgeRestricted,
            metadata.ScheduledStartAt, metadata.ActualStartAt, metadata.ActualEndAt);
    }
}

/// <summary>
/// GET /channels/{channelId}의 응답 본문인 채널 정보입니다.
/// </summary>
/// <param name="ChannelId">채널 ID.</param>
/// <param name="Title">채널 제목.</param>
/// <param name="Description">채널 설명.</param>
/// <param name="CustomUrl">채널의 사용자 지정 URL(핸들).</param>
/// <param name="PublishedAt">채널을 만든 UTC 시각.</param>
/// <param name="SubscriberCount">구독자 수.</param>
/// <param name="HiddenSubscriberCount">True면 구독자 수를 숨긴 채널이고, false면 공개한 채널입니다.</param>
/// <param name="ViewCount">채널 전체 조회수.</param>
/// <param name="VideoCount">채널에 올라온 영상 수.</param>
/// <param name="Status">추적 상태.</param>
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
    TrackingStatus Status)
{
    /// <summary>
    /// 채널 엔티티를 응답으로 바꿉니다.
    /// </summary>
    /// <param name="channel">채널 엔티티.</param>
    /// <returns>채널 응답.</returns>
    public static ChannelResponse From(Channel channel) => new(
        channel.ChannelId, channel.Metadata.Title, channel.Metadata.Description,
        channel.Metadata.CustomUrl, channel.Metadata.PublishedAt,
        channel.SubscriberCount, channel.HiddenSubscriberCount, channel.ViewCount, channel.VideoCount, channel.Status);
}

/// <summary>
/// GET /channels의 응답 본문인 채널 목록입니다.
/// </summary>
/// <param name="RunId">마지막으로 성공한 run의 ID. 없으면 null.</param>
/// <param name="CollectedAt">마지막으로 성공한 run의 시작 UTC 시각. 없으면 null.</param>
/// <param name="Total">페이지로 나누기 전, 조건에 맞는 채널 수.</param>
/// <param name="Items">채널 목록.</param>
public sealed record ChannelListResponse(
    int? RunId,
    DateTime? CollectedAt,
    int Total,
    IReadOnlyList<ChannelSummaryResponse> Items);

/// <summary>
/// GET /channels의 항목인 채널 요약입니다. 설명은 GET /channels/{channelId}에만 담습니다.
/// </summary>
/// <param name="ChannelId">채널 ID.</param>
/// <param name="Title">채널 제목.</param>
/// <param name="CustomUrl">채널의 사용자 지정 URL(핸들).</param>
/// <param name="PublishedAt">채널을 만든 UTC 시각.</param>
/// <param name="SubscriberCount">구독자 수.</param>
/// <param name="HiddenSubscriberCount">True면 구독자 수를 숨긴 채널이고, false면 공개한 채널입니다.</param>
/// <param name="ViewCount">채널 전체 조회수.</param>
/// <param name="VideoCount">채널에 올라온 영상 수.</param>
/// <param name="TrackedVideoCount">이 채널이 올린 영상 가운데 소스에 있는 영상 수. 지금 조회되지 않는 영상도 셉니다.</param>
/// <param name="Status">추적 상태.</param>
public sealed record ChannelSummaryResponse(
    string ChannelId,
    string Title,
    string? CustomUrl,
    DateTime? PublishedAt,
    long? SubscriberCount,
    bool? HiddenSubscriberCount,
    long? ViewCount,
    long? VideoCount,
    int TrackedVideoCount,
    TrackingStatus Status)
{
    /// <summary>
    /// 채널 조회 결과를 요약으로 바꾸는 식을 가져옵니다. 쿼리에 넣어 요약에 쓰는 컬럼만 읽습니다.
    /// </summary>
    internal static Expression<Func<ChannelRow, ChannelSummaryResponse>> FromRow { get; } = x => new(
        x.Channel.ChannelId, x.Channel.Metadata.Title, x.Channel.Metadata.CustomUrl, x.Channel.Metadata.PublishedAt,
        x.Channel.SubscriberCount, x.Channel.HiddenSubscriberCount, x.Channel.ViewCount, x.Channel.VideoCount,
        x.TrackedVideoCount, x.Channel.Status);
}

/// <summary>
/// GET /channels/{channelId}/history의 항목인 run 하나의 채널 통계입니다.
/// </summary>
/// <param name="CollectedAt">이 통계를 수집한 run의 시작 UTC 시각.</param>
/// <param name="SubscriberCount">구독자 수.</param>
/// <param name="ViewCount">채널 전체 조회수.</param>
/// <param name="VideoCount">채널에 올라온 영상 수.</param>
/// <param name="RunId">이 통계를 수집한 run의 ID.</param>
public sealed record ChannelStatsResponse(
    DateTime CollectedAt,
    long? SubscriberCount,
    long? ViewCount,
    long? VideoCount,
    int RunId)
{
    /// <summary>
    /// 채널 통계 이력 엔티티를 응답으로 바꿉니다.
    /// </summary>
    /// <param name="stats">채널 통계 이력 엔티티.</param>
    /// <param name="collectedAt">그 통계를 수집한 run의 시작 UTC 시각.</param>
    /// <returns>채널 통계 응답.</returns>
    public static ChannelStatsResponse From(ChannelStatsHistory stats, DateTime collectedAt) =>
        new(collectedAt, stats.SubscriberCount, stats.ViewCount, stats.VideoCount, stats.RunId);
}

/// <summary>
/// GET /channels/{channelId}/metadata-history의 항목인 채널 메타데이터 이력입니다.
/// </summary>
/// <param name="RecordedDate">기록한 날짜(KST).</param>
/// <param name="RunId">이 이력을 남긴 run의 ID.</param>
/// <param name="Title">채널 제목.</param>
/// <param name="Description">채널 설명.</param>
/// <param name="CustomUrl">채널의 사용자 지정 URL(핸들).</param>
/// <param name="PublishedAt">채널을 만든 UTC 시각.</param>
public sealed record ChannelMetadataResponse(
    DateOnly RecordedDate,
    int RunId,
    string Title,
    string? Description,
    string? CustomUrl,
    DateTime? PublishedAt)
{
    /// <summary>
    /// 채널 메타데이터 이력 엔티티를 응답으로 바꿉니다.
    /// </summary>
    /// <param name="history">채널 메타데이터 이력 엔티티.</param>
    /// <returns>채널 메타데이터 이력 응답.</returns>
    public static ChannelMetadataResponse From(ChannelMetadataHistory history) =>
        new(
            history.RecordedDate, history.RunId,
            history.Metadata.Title, history.Metadata.Description, history.Metadata.CustomUrl, history.Metadata.PublishedAt);
}

/// <summary>
/// 영상·채널 상태 이력 API의 항목인 상태 이력입니다.
/// </summary>
/// <param name="RecordedDate">기록한 날짜(KST).</param>
/// <param name="Status">바뀐 뒤의 추적 상태.</param>
/// <param name="RunId">이 이력을 남긴 run의 ID.</param>
public sealed record StatusHistoryResponse(
    DateOnly RecordedDate,
    TrackingStatus Status,
    int RunId)
{
    /// <summary>
    /// 영상 상태 이력 엔티티를 응답으로 바꿉니다.
    /// </summary>
    /// <param name="history">영상 상태 이력 엔티티.</param>
    /// <returns>상태 이력 응답.</returns>
    public static StatusHistoryResponse From(VideoStatusHistory history) =>
        new(history.RecordedDate, history.Status, history.RunId);

    /// <summary>
    /// 채널 상태 이력 엔티티를 응답으로 바꿉니다.
    /// </summary>
    /// <param name="history">채널 상태 이력 엔티티.</param>
    /// <returns>상태 이력 응답.</returns>
    public static StatusHistoryResponse From(ChannelStatusHistory history) =>
        new(history.RecordedDate, history.Status, history.RunId);
}

/// <summary>
/// GET /collection-runs의 항목인 수집 run 정보입니다.
/// </summary>
/// <param name="Id">run ID.</param>
/// <param name="Trigger">run을 시작한 계기.</param>
/// <param name="Status">run의 진행 상태.</param>
/// <param name="StartedAt">시작한 UTC 시각.</param>
/// <param name="FinishedAt">끝난 UTC 시각. 실행 중이면 null.</param>
/// <param name="Error">실패나 중단 사유.</param>
/// <param name="SourceCount">소스가 준 영상 ID 수. 소스 조회 전에 실패하면 null.</param>
/// <param name="VideoCount">API가 반환한 영상 수.</param>
/// <param name="NewVideoCount">새로 추가한 영상 수.</param>
/// <param name="VideoMetadataChangeCount">메타데이터가 바뀐 영상 수.</param>
/// <param name="ChannelCount">반환된 영상이 참조하는 채널 수.</param>
/// <param name="NewChannelCount">새로 추가한 채널 수.</param>
/// <param name="ChannelMetadataChangeCount">메타데이터가 바뀐 채널 수.</param>
/// <param name="UnavailableTransitionCount">이용 불가로 바뀐 영상과 채널 수의 합.</param>
/// <param name="UntrackedTransitionCount">추적 제외로 바뀐 영상과 채널 수의 합.</param>
/// <param name="QuotaUnits">이 run이 쓴 YouTube API 쿼터 유닛.</param>
public sealed record RunResponse(
    int Id,
    RunTrigger Trigger,
    RunStatus Status,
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
    /// <summary>
    /// 수집 run 엔티티를 응답으로 바꿉니다.
    /// </summary>
    /// <param name="run">수집 run 엔티티.</param>
    /// <returns>수집 run 응답.</returns>
    public static RunResponse From(Run run) => new(
        run.Id, run.Trigger, run.Status, run.StartedAt, run.FinishedAt, run.Error, run.SourceCount,
        run.VideoCount, run.NewVideoCount, run.VideoMetadataChangeCount,
        run.ChannelCount, run.NewChannelCount, run.ChannelMetadataChangeCount,
        run.UnavailableTransitionCount, run.UntrackedTransitionCount, run.QuotaUnits);
}

/// <summary>
/// GET /changes의 응답 본문인 두 run 사이의 변경 기록입니다.
/// </summary>
/// <param name="FromRunId">범위의 시작 run ID. 이 run이 남긴 변경은 담지 않습니다.</param>
/// <param name="ToRunId">범위의 끝 run ID. 이 run이 남긴 변경까지 담습니다.</param>
/// <param name="Videos">범위 안에서 처음 기록되었거나 바뀐 영상.</param>
/// <param name="Channels">범위 안에서 처음 기록되었거나 바뀐 채널.</param>
public sealed record ChangeLogResponse(
    int FromRunId,
    int ToRunId,
    IReadOnlyList<TrackedChangesResponse> Videos,
    IReadOnlyList<TrackedChangesResponse> Channels);

/// <summary>
/// 영상이나 채널 하나의 변경 기록입니다.
/// 범위 안에서 바뀐 필드의 값을 시점별로 한 번씩만 담습니다. 어떤 변경의 이전 값은 바로 앞 항목에 있습니다.
/// </summary>
/// <param name="Id">영상 또는 채널 ID.</param>
/// <param name="Title">현재 제목.</param>
/// <param name="IsNew">True면 범위 안에서 처음 기록한 대상이고, false면 범위 전부터 기록하던 대상입니다.</param>
/// <param name="Timeline">
/// 시간순의 시점별 값. 첫 항목은 시작 상태(범위 전부터 기록하던 대상은 run from 시점, 처음 기록한 대상은 처음 기록한 run)이고,
/// 이후 항목은 변경이 있었던 run마다 그 run에서 바뀐 필드의 새 값입니다. 바뀐 필드가 없으면 빈 목록.
/// </param>
public sealed record TrackedChangesResponse(
    string Id,
    string Title,
    bool IsNew,
    IReadOnlyList<RunValuesResponse> Timeline);

/// <summary>
/// 한 시점의 필드 값입니다.
/// </summary>
/// <param name="RunId">시점을 나타내는 run의 ID. 시작 상태면 그 run 시점의 값이고, 그 밖에는 변경을 기록한 run입니다.</param>
/// <param name="RecordedDate">그 run이 시작한 KST 날짜.</param>
/// <param name="Values">
/// 필드 이름별 값. 메타데이터 필드는 메타데이터 이력 응답의 속성 이름을 쓰고, 추적 상태는 "status"입니다.
/// </param>
public sealed record RunValuesResponse(
    int RunId,
    DateOnly RecordedDate,
    IReadOnlyDictionary<string, object?> Values);

/// <summary>
/// GET /view-growth의 응답 본문인 조회수 증가 순위입니다.
/// </summary>
/// <param name="From">비교의 시작 run. 성공한 run이 없으면 null.</param>
/// <param name="To">비교의 끝 run. 성공한 run이 없으면 null.</param>
/// <param name="Total">limit로 자르기 전, 증가량을 구한 영상 수.</param>
/// <param name="Excluded">끝 run에서 조회했지만 시작이나 끝의 조회수를 알 수 없어 뺀 영상 수.</param>
/// <param name="Items">증가량 내림차순의 영상 목록.</param>
public sealed record ViewGrowthResponse(
    RunPointResponse? From,
    RunPointResponse? To,
    int Total,
    int Excluded,
    IReadOnlyList<ViewGrowthItemResponse> Items);

/// <summary>
/// 비교에 쓴 run과 그 수집 시각입니다.
/// </summary>
/// <param name="RunId">run의 ID.</param>
/// <param name="CollectedAt">run의 시작 UTC 시각.</param>
public sealed record RunPointResponse(int RunId, DateTime CollectedAt)
{
    /// <summary>
    /// run 엔티티를 응답으로 바꿉니다.
    /// </summary>
    /// <param name="run">run 엔티티.</param>
    /// <returns>run과 수집 시각.</returns>
    public static RunPointResponse From(Run run) => new(run.Id, run.StartedAt);
}

/// <summary>
/// GET /view-growth의 항목인 영상 하나의 조회수 증가입니다.
/// </summary>
/// <param name="VideoId">영상 ID.</param>
/// <param name="Title">영상 제목.</param>
/// <param name="ChannelId">영상을 올린 채널 ID.</param>
/// <param name="ChannelTitle">영상을 올린 채널 제목.</param>
/// <param name="PublishedAt">게시한 UTC 시각.</param>
/// <param name="DurationSeconds">영상 길이(초).</param>
/// <param name="PrivacyStatus">공개 상태.</param>
/// <param name="Status">현재 추적 상태.</param>
/// <param name="FromViewCount">시작 run의 조회수. 시작 run 뒤에 게시한 영상이면 0.</param>
/// <param name="ToViewCount">끝 run의 조회수.</param>
/// <param name="Growth">늘어난 조회수. 조회수가 줄었으면 음수.</param>
public sealed record ViewGrowthItemResponse(
    string VideoId,
    string Title,
    string ChannelId,
    string ChannelTitle,
    DateTime? PublishedAt,
    int DurationSeconds,
    string? PrivacyStatus,
    TrackingStatus Status,
    long FromViewCount,
    long ToViewCount,
    long Growth);

/// <summary>
/// GET /milestones의 응답 본문인 조회수 돌파 기록입니다.
/// </summary>
/// <param name="Views">기준 조회수.</param>
/// <param name="RunId">마지막으로 성공한 run의 ID. 없으면 null.</param>
/// <param name="CollectedAt">마지막으로 성공한 run의 시작 UTC 시각. 없으면 null.</param>
/// <param name="Total">페이지로 나누기 전, 조회수가 기준 이상인 영상 수.</param>
/// <param name="Items">최근에 기준을 넘은 순서의 영상 목록.</param>
public sealed record MilestoneListResponse(
    long Views,
    int? RunId,
    DateTime? CollectedAt,
    int Total,
    IReadOnlyList<MilestoneResponse> Items);

/// <summary>
/// GET /milestones의 항목인 영상 하나의 조회수 돌파 기록입니다. 기준을 넘은 시각은 LastBelow와 FirstReached 사이입니다.
/// </summary>
/// <param name="VideoId">영상 ID.</param>
/// <param name="Title">영상 제목.</param>
/// <param name="ChannelId">영상을 올린 채널 ID.</param>
/// <param name="ChannelTitle">영상을 올린 채널 제목.</param>
/// <param name="PublishedAt">게시한 UTC 시각.</param>
/// <param name="DurationSeconds">영상 길이(초).</param>
/// <param name="PrivacyStatus">공개 상태.</param>
/// <param name="Status">현재 추적 상태.</param>
/// <param name="ViewCount">마지막으로 조회된 조회수.</param>
/// <param name="LastBelow">기준을 넘기 전의 마지막 기록. 첫 기록부터 기준 이상이면 null.</param>
/// <param name="FirstReached">기준 이상이 된 첫 기록.</param>
public sealed record MilestoneResponse(
    string VideoId,
    string Title,
    string ChannelId,
    string ChannelTitle,
    DateTime? PublishedAt,
    int DurationSeconds,
    string? PrivacyStatus,
    TrackingStatus Status,
    long ViewCount,
    ViewPointResponse? LastBelow,
    ViewPointResponse FirstReached);

/// <summary>
/// run 하나가 기록한 영상의 조회수입니다.
/// </summary>
/// <param name="RunId">run의 ID.</param>
/// <param name="CollectedAt">run의 시작 UTC 시각.</param>
/// <param name="ViewCount">조회수.</param>
public sealed record ViewPointResponse(int RunId, DateTime CollectedAt, long ViewCount);
