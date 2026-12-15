using YoutubeStatKeeper.Service.Endpoints;
using YoutubeStatKeeper.Service.Models;

namespace YoutubeStatKeeper.Tests.Endpoints;

/// <summary>
/// <see cref="ChangeLog"/>가 두 run 사이의 변경을 대상별 시간순으로 빠짐없이 모으는지 검증하는 테스트입니다.
/// </summary>
public class ChangeLogTests
{
    // 테스트 데이터
    private static readonly VideoMetadata BaseVideo = new("A", "c1", "Ch", null, 60);
    private static readonly Dictionary<string, string> Titles = new() { ["v1"] = "Current", ["v2"] = "Other" };

    /// <summary>
    /// 영상 메타데이터 스냅숏을 만듭니다. 이력 ID는 run ID와 같게 둡니다.
    /// </summary>
    /// <param name="videoId">영상 ID.</param>
    /// <param name="runId">기록한 run ID.</param>
    /// <param name="metadata">메타데이터.</param>
    /// <returns>스냅숏.</returns>
    private static MetadataSnapshot<VideoMetadata> Metadata(string videoId, int runId, VideoMetadata metadata) =>
        new(runId, videoId, runId, new DateOnly(2026, 10, runId), metadata);

    /// <summary>
    /// 상태 스냅숏을 만듭니다. 이력 ID는 run ID와 같게 둡니다.
    /// </summary>
    /// <param name="videoId">영상 ID.</param>
    /// <param name="runId">기록한 run ID.</param>
    /// <param name="status">바뀐 뒤의 상태.</param>
    /// <returns>스냅숏.</returns>
    private static StatusSnapshot Status(string videoId, int runId, TrackingStatus status) =>
        new(runId, videoId, runId, new DateOnly(2026, 10, runId), status);

    /// <summary>
    /// 영상 변경 기록을 만듭니다.
    /// </summary>
    /// <param name="from">범위의 시작 run ID.</param>
    /// <param name="to">범위의 끝 run ID.</param>
    /// <param name="metadata">메타데이터 이력.</param>
    /// <param name="statuses">상태 이력.</param>
    /// <returns>영상별 변경 기록.</returns>
    private static List<TrackedChangesResponse> Build(
        int from, int to, MetadataSnapshot<VideoMetadata>[] metadata, StatusSnapshot[] statuses) =>
        ChangeLog.Build(
            new RunRange(from, from == 0 ? DateOnly.MinValue : new DateOnly(2026, 10, from), to),
            metadata,
            statuses,
            MetadataChanges.VideoFields,
            Titles);

    /// <summary>
    /// 필드별 값을 "{필드=값,...}" 꼴로 이어 순서까지 비교할 수 있게 합니다. 목록 값은 "|"로 잇습니다.
    /// </summary>
    /// <param name="values">필드 이름별 값.</param>
    /// <returns>이은 문자열. 값이 없으면 "-".</returns>
    private static string Values(IReadOnlyDictionary<string, object?>? values) =>
        values is null ? "-" : "{" + string.Join(",", values.Select(p => $"{p.Key}={Text(p.Value)}")) + "}";

    /// <summary>
    /// 값 하나를 비교용 문자열로 바꿉니다.
    /// </summary>
    /// <param name="value">값.</param>
    /// <returns>목록이면 "|"로 이은 문자열, 아니면 값의 문자열.</returns>
    private static string? Text(object? value) =>
        value is not string && value is IEnumerable<string> items ? string.Join("|", items) : value?.ToString();

    /// <summary>
    /// 시점 목록을 "run{...} run{...} ..." 꼴로 이어 순서까지 비교할 수 있게 합니다.
    /// </summary>
    /// <param name="changes">대상 하나의 변경 기록.</param>
    /// <returns>이은 문자열.</returns>
    private static string Describe(TrackedChangesResponse changes) =>
        string.Join(" ", changes.Timeline.Select(r => $"{r.RunId}{Values(r.Values)}"));

    /// <summary>
    /// 범위 안에서 바뀌었다가 되돌아온 값도 두 변경으로 모두 담는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Build_ChangedAndReverted_ListsBothChanges()
    {
        // Arrange
        // run 1에 처음 기록하고, run 5에서 A → B, run 9에서 B → A로 바꿉니다.
        MetadataSnapshot<VideoMetadata>[] metadata =
        [
            Metadata("v1", 1, BaseVideo),
            Metadata("v1", 5, BaseVideo with { Title = "B" }),
            Metadata("v1", 9, BaseVideo),
        ];

        // Act
        // run 3 이후부터 run 12까지를 모읍니다.
        TrackedChangesResponse changes = Build(3, 12, metadata, []).Single();

        // Assert
        // 처음 기록은 범위 앞이라 run 3 시점이 시작 상태이고, 그 뒤로 두 변경이 시간순으로 담겨야 합니다.
        await Assert.That(changes.Id).IsEqualTo("v1");
        await Assert.That(changes.Title).IsEqualTo("Current");
        await Assert.That(changes.IsNew).IsFalse();
        await Assert.That(Describe(changes)).IsEqualTo("3{title=A} 5{title=B} 9{title=A}");
    }

    /// <summary>
    /// 범위의 시작 run과 그 앞, 끝 run 뒤의 변경은 담지 않고, 시작 run의 값을 비교 기준으로 쓰는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Build_ChangesOutsideRange_Excluded()
    {
        // Arrange
        // run 2, 4, 6, 8에서 제목을 차례로 바꿉니다.
        MetadataSnapshot<VideoMetadata>[] metadata =
        [
            Metadata("v1", 1, BaseVideo),
            Metadata("v1", 2, BaseVideo with { Title = "T2" }),
            Metadata("v1", 4, BaseVideo with { Title = "T4" }),
            Metadata("v1", 6, BaseVideo with { Title = "T6" }),
            Metadata("v1", 8, BaseVideo with { Title = "T8" }),
        ];

        // Act
        // run 2 이후부터 run 6까지를 모읍니다.
        TrackedChangesResponse changes = Build(2, 6, metadata, []).Single();

        // Assert
        // 시작 상태는 run 2 시점의 값이고, run 4와 6의 변경만 담겨야 합니다.
        await Assert.That(Describe(changes)).IsEqualTo("2{title=T2} 4{title=T4} 6{title=T6}");
    }

    /// <summary>
    /// 상태 변경을 같은 목록에 시간순으로 담고, 처음 기록할 때의 상태는 변경으로 보지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Build_StatusChanges_MergedInTimeOrder()
    {
        // Arrange
        // run 1에 처음 기록하고, run 3에서 이용 불가, run 4에서 제목 변경, run 5에서 다시 이용 가능이 됩니다.
        MetadataSnapshot<VideoMetadata>[] metadata =
        [
            Metadata("v1", 1, BaseVideo),
            Metadata("v1", 4, BaseVideo with { Title = "B" }),
        ];
        StatusSnapshot[] statuses =
        [
            Status("v1", 1, TrackingStatus.Available),
            Status("v1", 3, TrackingStatus.Unavailable),
            Status("v1", 5, TrackingStatus.Available),
        ];

        // Act
        // 처음부터 모읍니다.
        TrackedChangesResponse changes = Build(0, 5, metadata, statuses).Single();

        // Assert
        // 처음 기록한 대상이라 run 1이 시작 상태이고, 상태와 제목 변경이 run 순서대로 담겨야 합니다.
        await Assert.That(changes.IsNew).IsTrue();
        await Assert.That(Describe(changes))
            .IsEqualTo("1{status=Available,title=A} 3{status=Unavailable} 4{title=B} 5{status=Available}");
    }

    /// <summary>
    /// 같은 run에서 함께 바뀐 메타데이터 필드와 상태를 한 항목으로 묶는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Build_SameRunChanges_GroupedIntoOneEntry()
    {
        // Arrange
        // run 2에서 제목, 태그, 상태가 함께 바뀝니다.
        MetadataSnapshot<VideoMetadata>[] metadata =
        [
            Metadata("v1", 1, BaseVideo),
            Metadata("v1", 2, BaseVideo with { Title = "B", Tags = "x" }),
        ];
        StatusSnapshot[] statuses =
        [
            Status("v1", 1, TrackingStatus.Available),
            Status("v1", 2, TrackingStatus.Unavailable),
        ];

        // Act
        // run 1 이후를 모읍니다.
        TrackedChangesResponse changes = Build(1, 2, metadata, statuses).Single();

        // Assert
        // 시작 상태 뒤의 run 2 항목 하나에 메타데이터 필드 순서대로, 상태는 마지막에 담겨야 합니다.
        await Assert.That(changes.Timeline.Count).IsEqualTo(2);
        await Assert.That(Values(changes.Timeline[1].Values)).IsEqualTo("{title=B,tags=x,status=Unavailable}");
        await Assert.That(changes.Timeline[1].RecordedDate).IsEqualTo(new DateOnly(2026, 10, 2));
    }

    /// <summary>
    /// 범위 안에서 처음 기록한 대상은 바뀌지 않았어도 담고, 범위 전부터 있던 대상은 바뀌지 않았으면 빼는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Build_NewAndUnchangedTargets_OnlyNewIncluded()
    {
        // Arrange
        // v1은 범위 앞에 기록만 있고, v2는 범위 안에서 처음 기록합니다.
        MetadataSnapshot<VideoMetadata>[] metadata = [Metadata("v1", 1, BaseVideo), Metadata("v2", 3, BaseVideo)];

        // Act
        // run 2 이후부터 run 3까지를 모읍니다.
        List<TrackedChangesResponse> changes = Build(2, 3, metadata, []);

        // Assert
        // v2만 처음 기록한 대상으로, 시점 목록 없이 담겨야 합니다.
        TrackedChangesResponse v2 = changes.Single();
        await Assert.That(v2.Id).IsEqualTo("v2");
        await Assert.That(v2.IsNew).IsTrue();
        await Assert.That(v2.Timeline).IsEmpty();
    }

    /// <summary>
    /// 영상의 채널 제목 변경은 기록에 담지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Build_ChannelTitleChange_IgnoredForVideos()
    {
        // Arrange
        // run 2에서 채널 제목만 바꿉니다.
        MetadataSnapshot<VideoMetadata>[] metadata =
        [
            Metadata("v1", 1, BaseVideo),
            Metadata("v1", 2, BaseVideo with { ChannelTitle = "Renamed" }),
        ];

        // Act & Assert
        // 담을 대상이 없어야 합니다.
        await Assert.That(Build(1, 2, metadata, [])).IsEmpty();
    }
}
