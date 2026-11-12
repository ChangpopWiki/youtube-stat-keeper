using TUnit.Assertions.Enums;
using YoutubeStatKeeper.Service.VideoSource;

namespace YoutubeStatKeeper.Tests.VideoSource;

/// <summary>
/// <see cref="VideoIds"/>의 형식 검사와 정규화를 검증하는 테스트입니다.
/// </summary>
public class VideoIdsTests
{
    /// <summary>
    /// 허용 문자 11자면 올바른 ID로 보는지 확인합니다.
    /// </summary>
    /// <param name="id">검사할 ID.</param>
    [Test]
    [Arguments("dQw4w9WgXcQ")]
    [Arguments("abc_DEF-123")]
    [Arguments("00000000000")]
    public async Task IsValid_ElevenAllowedChars_ReturnsTrue(string id)
    {
        // Act & Assert
        // 올바른 ID로 판정해야 합니다.
        await Assert.That(VideoIds.IsValid(id)).IsTrue();
    }

    /// <summary>
    /// 길이가 다르거나 허용하지 않는 문자가 있으면 잘못된 ID로 보는지 확인합니다.
    /// </summary>
    /// <param name="id">검사할 ID.</param>
    [Test]
    [Arguments("")]
    [Arguments("abcdefghij")]
    [Arguments("abcdefghijkl")]
    [Arguments("abcdefghi!k")]
    [Arguments("abcdefghi k")]
    [Arguments("abcdefghi.k")]
    [Arguments("abcdefghiék")]
    [Arguments(" dQw4w9WgXcQ")]
    public async Task IsValid_WrongLengthOrIllegalChars_ReturnsFalse(string id)
    {
        // Act & Assert
        // 잘못된 ID로 판정해야 합니다.
        await Assert.That(VideoIds.IsValid(id)).IsFalse();
    }

    /// <summary>
    /// 앞뒤 공백을 지운 뒤 검사하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Normalize_SurroundingWhitespace_TrimsBeforeValidating()
    {
        // Act
        // 공백이 붙은 ID를 정규화합니다.
        var (valid, invalid) = VideoIds.Normalize(["  dQw4w9WgXcQ\t", "\nabc_DEF-123 "]);

        // Assert
        // 공백을 지운 ID가 올바른 목록에 있고, 잘못된 목록은 비어야 합니다.
        await Assert.That(valid).IsEquivalentTo(new[] { "dQw4w9WgXcQ", "abc_DEF-123" });
        await Assert.That(invalid).IsEmpty();
    }

    /// <summary>
    /// 중복 ID를 지우고 처음 등장한 순서를 지키는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Normalize_DuplicateIds_DedupesPreservingFirstSeenOrder()
    {
        // Act
        // 중복이 섞인 ID를 정규화합니다.
        var (valid, _) = VideoIds.Normalize(["bbbbbbbbbbb", "aaaaaaaaaaa", "bbbbbbbbbbb", " aaaaaaaaaaa", "ccccccccccc"]);

        // Assert
        // 처음 등장 순서대로 하나씩만 남아야 합니다.
        await Assert.That(valid)
            .IsEquivalentTo(new[] { "bbbbbbbbbbb", "aaaaaaaaaaa", "ccccccccccc" }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// 형식이 맞지 않는 ID를 따로 모으는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Normalize_InvalidIds_CollectsThemSeparately()
    {
        // Act
        // 잘못된 ID가 섞인 목록을 정규화합니다.
        var (valid, invalid) = VideoIds.Normalize(["short", "aaaaaaaaaaa", "waytoolongid123", "bad!bad!bad"]);

        // Assert
        // 올바른 ID와 잘못된 ID가 나뉘어야 합니다.
        await Assert.That(valid).IsEquivalentTo(new[] { "aaaaaaaaaaa" });
        await Assert.That(invalid).IsEquivalentTo(new[] { "short", "waytoolongid123", "bad!bad!bad" });
    }

    /// <summary>
    /// 빈 입력이면 두 목록 모두 비는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Normalize_Empty_ReturnsEmpty()
    {
        // Act
        // 빈 목록을 정규화합니다.
        var (valid, invalid) = VideoIds.Normalize([]);

        // Assert
        // 두 목록 모두 비어야 합니다.
        await Assert.That(valid).IsEmpty();
        await Assert.That(invalid).IsEmpty();
    }
}
