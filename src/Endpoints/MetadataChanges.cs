using YoutubeStatKeeper.Service.Models;

namespace YoutubeStatKeeper.Service.Endpoints;

/// <summary>
/// 메타데이터 이력 행 하나에서 비교에 필요한 값만 꺼낸 스냅숏입니다.
/// </summary>
/// <typeparam name="TMetadata">메타데이터 형식.</typeparam>
/// <param name="HistoryId">이력 행의 ID. 같은 대상의 이력 사이에서 기록 순서를 정합니다.</param>
/// <param name="TrackedId">영상 또는 채널 ID.</param>
/// <param name="RunId">이 이력을 남긴 run의 ID.</param>
/// <param name="RecordedDate">기록한 날짜(KST).</param>
/// <param name="Metadata">기록 시점의 메타데이터.</param>
internal sealed record MetadataSnapshot<TMetadata>(
    int HistoryId,
    string TrackedId,
    int RunId,
    DateOnly RecordedDate,
    TMetadata Metadata);

/// <summary>
/// 상태 이력 행 하나에서 비교에 필요한 값만 꺼낸 스냅숏입니다.
/// </summary>
/// <param name="HistoryId">이력 행의 ID. 같은 대상의 이력 사이에서 기록 순서를 정합니다.</param>
/// <param name="TrackedId">영상 또는 채널 ID.</param>
/// <param name="RunId">이 이력을 남긴 run의 ID.</param>
/// <param name="RecordedDate">기록한 날짜(KST).</param>
/// <param name="Status">바뀐 뒤의 추적 상태.</param>
internal sealed record StatusSnapshot(
    int HistoryId,
    string TrackedId,
    int RunId,
    DateOnly RecordedDate,
    TrackingStatus Status);

/// <summary>
/// 메타데이터의 필드 하나를 비교할 값과 응답에 내보낼 값으로 꺼내는 정의입니다.
/// </summary>
/// <typeparam name="TMetadata">메타데이터 형식.</typeparam>
/// <param name="Name">응답에 쓰는 필드 이름. 메타데이터 이력 응답의 속성 이름과 같습니다.</param>
/// <param name="GetStoredValue">변경 여부를 비교할 저장 값을 꺼내는 함수.</param>
/// <param name="GetResponseValue">응답에 내보낼 값을 꺼내는 함수.</param>
internal sealed record MetadataField<TMetadata>(
    string Name,
    Func<TMetadata, object?> GetStoredValue,
    Func<TMetadata, object?> GetResponseValue)
{
    /// <summary>
    /// 저장 값을 그대로 응답에 내보내는 필드를 정의합니다.
    /// </summary>
    /// <param name="name">응답에 쓰는 필드 이름.</param>
    /// <param name="getValue">값을 꺼내는 함수.</param>
    public MetadataField(string name, Func<TMetadata, object?> getValue)
        : this(name, getValue, getValue)
    {
    }
}

/// <summary>
/// 메타데이터 필드 하나의 변경입니다.
/// </summary>
/// <param name="Field">필드 이름. 메타데이터 이력 응답의 속성 이름과 같습니다.</param>
/// <param name="Before">이전 값.</param>
/// <param name="After">이후 값.</param>
internal sealed record FieldChange(string Field, object? Before, object? After);

/// <summary>
/// 메타데이터 두 개를 필드별로 비교해 바뀐 필드를 꺼내는 도우미입니다.
/// 이력은 바뀐 필드만이 아니라 메타데이터 전체를 남기므로, 무엇이 바뀌었는지는 이웃한 이력끼리 비교해야 알 수 있습니다.
/// </summary>
internal static class MetadataChanges
{
    /// <summary>
    /// 영상 메타데이터에서 비교하지 않는 필드입니다.
    /// 채널 제목은 채널 메타데이터 변경과 겹쳐, 채널 이름 하나가 바뀌면 그 채널의 영상마다 변경으로 나오므로 뺍니다.
    /// </summary>
    public static readonly IReadOnlySet<string> IgnoredVideoFields = new HashSet<string> { "channelTitle" };

    /// <summary>
    /// 영상 메타데이터의 비교 필드입니다. 목록인 값은 저장 형식으로 비교하고 목록으로 내보냅니다.
    /// </summary>
    public static readonly IReadOnlyList<MetadataField<VideoMetadata>> VideoFields =
    [
        new("title", m => m.Title),
        new("channelId", m => m.ChannelId),
        new("publishedAt", m => m.PublishedAt),
        new("durationSeconds", m => m.DurationSeconds),
        new("tags", m => m.Tags, m => m.GetTags()),
        new("description", m => m.Description),
        new("categoryId", m => m.CategoryId),
        new("privacyStatus", m => m.PrivacyStatus),
        new("embeddable", m => m.Embeddable),
        new("madeForKids", m => m.MadeForKids),
        new("regionAllowed", m => m.RegionAllowed, m => m.GetRegionAllowed()),
        new("regionBlocked", m => m.RegionBlocked, m => m.GetRegionBlocked()),
        new("isAgeRestricted", m => m.IsAgeRestricted),
        new("scheduledStartAt", m => m.ScheduledStartAt),
        new("actualStartAt", m => m.ActualStartAt),
        new("actualEndAt", m => m.ActualEndAt),
    ];

    /// <summary>
    /// 채널 메타데이터의 비교 필드입니다.
    /// </summary>
    public static readonly IReadOnlyList<MetadataField<ChannelMetadata>> ChannelFields =
    [
        new("title", m => m.Title),
        new("description", m => m.Description),
        new("customUrl", m => m.CustomUrl),
        new("publishedAt", m => m.PublishedAt),
    ];

    /// <summary>
    /// 두 메타데이터에서 저장 값이 다른 필드를 이전 값, 이후 값과 함께 모읍니다.
    /// </summary>
    /// <typeparam name="TMetadata">메타데이터 형식.</typeparam>
    /// <param name="before">이전 메타데이터.</param>
    /// <param name="after">이후 메타데이터.</param>
    /// <param name="fields">비교할 필드.</param>
    /// <returns>필드 정의 순서대로의 변경 목록.</returns>
    public static List<FieldChange> Compare<TMetadata>(
        TMetadata before, TMetadata after, IReadOnlyList<MetadataField<TMetadata>> fields) =>
        fields
            .Where(f => Equals(f.GetStoredValue(before), f.GetStoredValue(after)) is false)
            .Select(f => new FieldChange(f.Name, f.GetResponseValue(before), f.GetResponseValue(after)))
            .ToList();
}
