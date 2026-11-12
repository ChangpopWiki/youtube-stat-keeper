using YoutubeStatKeeper.Service.Models;

namespace YoutubeStatKeeper.Tests.Models;

/// <summary>
/// <see cref="VideoMetadata"/>가 목록인 값(태그, 국가 코드)을 저장 형식으로 잇고 다시 목록으로 읽는지 검증하는 테스트입니다.
/// </summary>
public class VideoMetadataTests
{
    /// <summary>
    /// 목록 값만 채운 영상 메타데이터를 만듭니다.
    /// </summary>
    /// <param name="tags">저장 형식의 태그.</param>
    /// <param name="regionAllowed">저장 형식의 시청 허용 국가 코드.</param>
    /// <param name="regionBlocked">저장 형식의 시청 차단 국가 코드.</param>
    /// <returns>영상 메타데이터.</returns>
    private static VideoMetadata MetadataWith(string? tags = null, string? regionAllowed = null, string? regionBlocked = null) =>
        new("T", "c1", "Ch", null, 0, Tags: tags, RegionAllowed: regionAllowed, RegionBlocked: regionBlocked);

    /// <summary>
    /// 목록이 없으면 태그와 국가 코드 모두 null로 잇는지 확인합니다.
    /// </summary>
    [Test]
    public async Task JoinTagsAndJoinRegions_Null_ReturnNull()
    {
        // Act & Assert
        // 둘 다 null이어야 합니다.
        await Assert.That(VideoMetadata.JoinTags(null)).IsNull();
        await Assert.That(VideoMetadata.JoinRegions(null)).IsNull();
    }

    /// <summary>
    /// 태그는 API가 준 순서 그대로 콤마로 잇는지 확인합니다.
    /// </summary>
    [Test]
    public async Task JoinTags_SeveralTags_KeepsOrder()
    {
        // Act & Assert
        // 순서를 바꾸지 않고 이어야 합니다.
        await Assert.That(VideoMetadata.JoinTags(["b", "a", "c"])).IsEqualTo("b,a,c");
    }

    /// <summary>
    /// 국가 코드를 정렬해 콤마로 잇는지 확인합니다.
    /// </summary>
    [Test]
    public async Task JoinRegions_Unsorted_ReturnsSortedCommaSeparated()
    {
        // Act & Assert
        // 정렬해 이은 문자열이어야 합니다.
        await Assert.That(VideoMetadata.JoinRegions(["US", "KR", "JP"])).IsEqualTo("JP,KR,US");
    }

    /// <summary>
    /// 국가 코드 순서만 다른 두 메타데이터를 같은 값으로 보는지 확인합니다. 정렬해 잇는 이유입니다.
    /// </summary>
    [Test]
    public async Task JoinRegions_SameCodesInDifferentOrder_ProduceEqualMetadata()
    {
        // Arrange
        // 같은 국가 코드를 다른 순서로 이은 메타데이터 둘을 준비합니다.
        VideoMetadata first = MetadataWith(regionBlocked: VideoMetadata.JoinRegions(["US", "KR"]));
        VideoMetadata second = MetadataWith(regionBlocked: VideoMetadata.JoinRegions(["KR", "US"]));

        // Act & Assert
        // 값 비교에서 같아야 합니다.
        await Assert.That(first == second).IsTrue();
    }

    /// <summary>
    /// 이은 태그와 국가 코드를 다시 읽으면 원래 목록이 되는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetTagsAndRegions_JoinedValues_ReturnOriginalLists()
    {
        // Arrange
        // 태그와 국가 코드를 이어 메타데이터를 준비합니다.
        VideoMetadata metadata = MetadataWith(
            tags: VideoMetadata.JoinTags(["music", "live stage"]),
            regionAllowed: VideoMetadata.JoinRegions(["KR"]),
            regionBlocked: VideoMetadata.JoinRegions(["US", "JP"]));

        // Act
        // 목록으로 읽습니다.
        IReadOnlyList<string> tags = metadata.GetTags();
        IReadOnlyList<string>? regionAllowed = metadata.GetRegionAllowed();
        IReadOnlyList<string>? regionBlocked = metadata.GetRegionBlocked();

        // Assert
        // 태그는 순서 그대로, 국가 코드는 정렬된 목록이어야 합니다.
        await Assert.That(tags.SequenceEqual(["music", "live stage"])).IsTrue();
        await Assert.That(regionAllowed?.SequenceEqual(["KR"])).IsTrue();
        await Assert.That(regionBlocked?.SequenceEqual(["JP", "US"])).IsTrue();
    }

    /// <summary>
    /// 값이 없으면 태그는 빈 목록이 되고, 국가 코드는 "정보 없음"을 뜻하는 null로 남는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetTagsAndRegions_Null_EmptyTagsAndNullRegions()
    {
        // Arrange
        // 목록 값이 없는 메타데이터를 준비합니다.
        VideoMetadata metadata = MetadataWith();

        // Act & Assert
        // 태그는 빈 목록, 국가 코드는 null이어야 합니다.
        await Assert.That(metadata.GetTags()).IsEmpty();
        await Assert.That(metadata.GetRegionAllowed()).IsNull();
        await Assert.That(metadata.GetRegionBlocked()).IsNull();
    }

    /// <summary>
    /// 빈 문자열은 태그와 국가 코드 모두 빈 목록으로 읽는지 확인합니다. 빈 목록과 "정보 없음"을 구별합니다.
    /// </summary>
    [Test]
    public async Task GetTagsAndRegions_EmptyString_EmptyLists()
    {
        // Arrange
        // 목록 값이 빈 문자열인 메타데이터를 준비합니다.
        VideoMetadata metadata = MetadataWith(tags: "", regionAllowed: "", regionBlocked: "");

        // Act & Assert
        // 모두 빈 목록이어야 합니다.
        await Assert.That(metadata.GetTags()).IsEmpty();
        await Assert.That(metadata.GetRegionAllowed()?.Count).IsEqualTo(0);
        await Assert.That(metadata.GetRegionBlocked()?.Count).IsEqualTo(0);
    }
}
