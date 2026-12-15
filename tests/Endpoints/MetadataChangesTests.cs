using System.Text.Json;
using YoutubeStatKeeper.Service.Endpoints;
using YoutubeStatKeeper.Service.Models;

namespace YoutubeStatKeeper.Tests.Endpoints;

/// <summary>
/// <see cref="MetadataChanges"/>의 비교 필드 정의와 필드별 비교를 검증하는 테스트입니다.
/// </summary>
public class MetadataChangesTests
{
    // 테스트 데이터
    private static readonly VideoMetadata BaseVideo = new("Title", "c1", "Ch", null, 60, Tags: "a,b");

    /// <summary>
    /// 이름 정책에 따라 레코드 생성자 매개변수 이름을 응답 속성 이름으로 바꿉니다.
    /// </summary>
    /// <param name="type">메타데이터 형식.</param>
    /// <returns>응답 속성 이름 목록.</returns>
    private static IEnumerable<string> ResponseNamesOf(Type type) =>
        type.GetConstructors().Single().GetParameters()
            .Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name ?? ""));

    /// <summary>
    /// 목록 값을 콤마로 이어 순서까지 비교할 수 있게 합니다.
    /// </summary>
    /// <param name="value">목록 값.</param>
    /// <returns>콤마로 이은 문자열. 목록이 아니면 null.</returns>
    private static string? Joined(object? value) =>
        value is IEnumerable<string> items ? string.Join(",", items) : null;

    /// <summary>
    /// 영상 비교 필드가 일부러 뺀 필드 말고 메타데이터의 모든 필드를 같은 순서로 덮는지 확인합니다.
    /// </summary>
    [Test]
    public async Task VideoFields_EveryMetadataParameterExceptIgnored_CoveredInOrder()
    {
        // Arrange
        // 메타데이터 필드에서 일부러 뺀 필드를 지웁니다.
        string expected = string.Join(",", ResponseNamesOf(typeof(VideoMetadata))
            .Where(name => MetadataChanges.IgnoredVideoFields.Contains(name) is false));

        // Act & Assert
        // 메타데이터에 필드를 더하면 비교 필드나 뺀 필드 중 한쪽에 더해야 합니다.
        await Assert.That(string.Join(",", MetadataChanges.VideoFields.Select(f => f.Name))).IsEqualTo(expected);
    }

    /// <summary>
    /// 채널 비교 필드가 메타데이터의 모든 필드를 같은 순서로 덮는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ChannelFields_EveryMetadataParameter_CoveredInOrder()
    {
        // Act & Assert
        // 메타데이터에 필드를 더하면 비교 필드에도 더해야 합니다.
        await Assert.That(string.Join(",", MetadataChanges.ChannelFields.Select(f => f.Name)))
            .IsEqualTo(string.Join(",", ResponseNamesOf(typeof(ChannelMetadata))));
    }

    /// <summary>
    /// 바뀐 필드만 이전 값, 이후 값과 함께 담고, 목록 필드는 목록으로 내보내는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Compare_ChangedFields_ReturnsOnlyChangedWithValues()
    {
        // Act
        // 제목과 태그만 바꾼 메타데이터를 비교합니다.
        List<FieldChange> changes = MetadataChanges.Compare(
            BaseVideo, BaseVideo with { Title = "New", Tags = "a,c" }, MetadataChanges.VideoFields);

        // Assert
        // 제목과 태그 두 필드만, 제목은 문자열로 태그는 목록으로 담겨야 합니다.
        await Assert.That(string.Join(",", changes.Select(c => c.Field))).IsEqualTo("title,tags");
        await Assert.That(changes[0].Before).IsEqualTo("Title");
        await Assert.That(changes[0].After).IsEqualTo("New");
        await Assert.That(Joined(changes[1].Before)).IsEqualTo("a,b");
        await Assert.That(Joined(changes[1].After)).IsEqualTo("a,c");
    }

    /// <summary>
    /// 같은 메타데이터를 비교하면 변경이 없는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Compare_SameMetadata_ReturnsEmpty()
    {
        // Act & Assert
        // 값이 같은 다른 인스턴스와 비교해도 변경이 없어야 합니다.
        await Assert.That(MetadataChanges.Compare(BaseVideo, BaseVideo with { }, MetadataChanges.VideoFields)).IsEmpty();
    }
}
