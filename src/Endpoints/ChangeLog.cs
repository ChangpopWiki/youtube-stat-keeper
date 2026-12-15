namespace YoutubeStatKeeper.Service.Endpoints;

/// <summary>
/// run 하나에서 필드 하나가 바뀐 변경입니다.
/// </summary>
/// <param name="RunId">변경을 기록한 run의 ID.</param>
/// <param name="RecordedDate">기록한 날짜(KST).</param>
/// <param name="Field">필드 이름.</param>
/// <param name="Before">바로 앞 기록의 값.</param>
/// <param name="After">이 run이 기록한 값.</param>
internal sealed record FieldChangeAtRun(int RunId, DateOnly RecordedDate, string Field, object? Before, object? After);

/// <summary>
/// 변경 기록을 모을 run 범위입니다. from 초과 to 이하의 run이 남긴 변경을 담습니다.
/// </summary>
/// <param name="FromRunId">범위의 시작 run ID. 이 run이 남긴 변경은 담지 않습니다. 0이면 처음부터입니다.</param>
/// <param name="FromDate">시작 run의 스냅숏 날짜(KST). 범위 전부터 기록하던 대상의 시작 상태에 씁니다.</param>
/// <param name="ToRunId">범위의 끝 run ID. 이 run이 남긴 변경까지 담습니다.</param>
internal sealed record RunRange(int FromRunId, DateOnly FromDate, int ToRunId);

/// <summary>
/// 두 run 사이에 영상·채널마다 일어난 메타데이터와 추적 상태 변경을 시간순으로 모으는 도우미입니다.
/// 이력은 run이 변경을 감지할 때만 남으므로, 범위 안의 이력을 같은 대상의 바로 앞 이력과 차례로 비교하면 빠짐없는 변경 기록이 됩니다.
/// </summary>
internal static class ChangeLog
{
    /// <summary>
    /// 추적 상태 변경에 쓰는 필드 이름입니다.
    /// </summary>
    public const string StatusField = "status";

    /// <summary>
    /// 대상마다 범위 안에서 바뀐 필드의 값을 시작 상태부터 시간순으로 모읍니다.
    /// </summary>
    /// <typeparam name="TMetadata">메타데이터 형식.</typeparam>
    /// <param name="range">변경 기록을 모을 run 범위.</param>
    /// <param name="metadataHistory">대상들의 메타데이터 이력. 범위 앞의 이력은 비교 기준으로만 씁니다.</param>
    /// <param name="statusHistory">대상들의 상태 이력. 범위 앞의 이력은 비교 기준으로만 씁니다.</param>
    /// <param name="fields">비교할 메타데이터 필드.</param>
    /// <param name="titles">대상 ID별 응답에 보일 제목.</param>
    /// <returns>대상 ID순의 변경 기록. 범위 안에서 처음 기록되지도, 바뀌지도 않은 대상은 담지 않습니다.</returns>
    public static List<TrackedChangesResponse> Build<TMetadata>(
        RunRange range,
        IReadOnlyCollection<MetadataSnapshot<TMetadata>> metadataHistory,
        IReadOnlyCollection<StatusSnapshot> statusHistory,
        IReadOnlyList<MetadataField<TMetadata>> fields,
        IReadOnlyDictionary<string, string> titles)
    {
        // 범위 밖의 이후 이력을 버리고, 대상별로 기록 순서대로 묶습니다.
        (int fromRunId, DateOnly fromDate, int toRunId) = range;
        ILookup<string, MetadataSnapshot<TMetadata>> metadataById = metadataHistory
            .Where(s => s.RunId <= toRunId)
            .OrderBy(s => s.HistoryId)
            .ToLookup(s => s.TrackedId);
        ILookup<string, StatusSnapshot> statusById = statusHistory
            .Where(s => s.RunId <= toRunId)
            .OrderBy(s => s.HistoryId)
            .ToLookup(s => s.TrackedId);

        // 대상마다 시작 시점과 변경을 모아 응답 형태로 바꾸고, 담을 것이 있는 대상만 남깁니다.
        return metadataById.Select(g => g.Key)
            .Union(statusById.Select(g => g.Key))
            .Order(StringComparer.Ordinal)
            .Select(id =>
            {
                // 범위 안에서 처음 기록한 대상이면 처음 기록한 run이, 아니면 run from이 시작 시점입니다.
                MetadataSnapshot<TMetadata>? first = metadataById[id].FirstOrDefault();
                bool isNew = first is not null && first.RunId > fromRunId;
                (int RunId, DateOnly RecordedDate) start = isNew && first is not null
                    ? (first.RunId, first.RecordedDate)
                    : (fromRunId, fromDate);
                List<FieldChangeAtRun> changes = MetadataChangesOf(fromRunId, metadataById[id], fields)
                    .Concat(StatusChangesOf(fromRunId, statusById[id]))
                    .OrderBy(c => c.RunId)
                    .ToList();
                return new TrackedChangesResponse(id, titles.GetValueOrDefault(id, ""), isNew, TimelineOf(start, changes));
            })
            .Where(t => t.IsNew || t.Timeline.Count > 0)
            .ToList();
    }

    /// <summary>
    /// 한 대상의 시간순 필드 변경을 시작 상태와 run별 새 값의 시점 목록으로 묶습니다.
    /// </summary>
    /// <param name="start">시작 시점의 run ID와 스냅숏 날짜.</param>
    /// <param name="changes">run 순서대로의 필드 변경.</param>
    /// <returns>시간순의 시점별 값. 바뀐 필드가 없으면 빈 목록.</returns>
    private static List<RunValuesResponse> TimelineOf(
        (int RunId, DateOnly RecordedDate) start, IReadOnlyList<FieldChangeAtRun> changes)
    {
        // 바뀐 것이 없으면 시작 상태도 담지 않습니다.
        if (changes.Count == 0)
            return [];

        // 시작 상태는 필드마다 첫 변경의 이전 값입니다.
        var startValues = new Dictionary<string, object?>();
        foreach (FieldChangeAtRun change in changes)
            startValues.TryAdd(change.Field, change.Before);

        // 시작 상태 뒤로, run별로 바뀐 필드의 새 값을 잇습니다.
        IEnumerable<RunValuesResponse> changedRuns = changes
            .GroupBy(c => (c.RunId, c.RecordedDate))
            .Select(g => new RunValuesResponse(
                g.Key.RunId, g.Key.RecordedDate, g.ToDictionary(c => c.Field, c => c.After)));
        return changedRuns.Prepend(new RunValuesResponse(start.RunId, start.RecordedDate, startValues)).ToList();
    }

    /// <summary>
    /// 한 대상의 메타데이터 이력에서 범위 안의 이력마다 바로 앞 이력과 달라진 필드를 꺼냅니다.
    /// </summary>
    /// <typeparam name="TMetadata">메타데이터 형식.</typeparam>
    /// <param name="fromRunId">범위의 시작 run ID.</param>
    /// <param name="history">기록 순서대로의 한 대상 메타데이터 이력.</param>
    /// <param name="fields">비교할 메타데이터 필드.</param>
    /// <returns>필드 변경.</returns>
    private static IEnumerable<FieldChangeAtRun> MetadataChangesOf<TMetadata>(
        int fromRunId, IEnumerable<MetadataSnapshot<TMetadata>> history, IReadOnlyList<MetadataField<TMetadata>> fields) =>
        history.Zip(history.Skip(1))
            .Where(pair => pair.Second.RunId > fromRunId)
            .SelectMany(pair => MetadataChanges.Compare(pair.First.Metadata, pair.Second.Metadata, fields)
                .Select(change => new FieldChangeAtRun(
                    pair.Second.RunId, pair.Second.RecordedDate, change.Field, change.Before, change.After)));

    /// <summary>
    /// 한 대상의 상태 이력에서 범위 안의 이력마다 바로 앞 이력에서 바뀐 상태를 꺼냅니다.
    /// 첫 상태 이력은 대상을 처음 기록할 때 남으므로 변경으로 보지 않습니다.
    /// </summary>
    /// <param name="fromRunId">범위의 시작 run ID.</param>
    /// <param name="history">기록 순서대로의 한 대상 상태 이력.</param>
    /// <returns>상태 변경.</returns>
    private static IEnumerable<FieldChangeAtRun> StatusChangesOf(int fromRunId, IEnumerable<StatusSnapshot> history) =>
        history.Zip(history.Skip(1))
            .Where(pair => pair.Second.RunId > fromRunId && pair.First.Status != pair.Second.Status)
            .Select(pair => new FieldChangeAtRun(
                pair.Second.RunId, pair.Second.RecordedDate, StatusField, pair.First.Status, pair.Second.Status));
}
