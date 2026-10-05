using TUnit.Assertions.Enums;
using YoutubeStatKeeper.Core.VideoSource;

namespace YoutubeStatKeeper.Tests.VideoSource;

public class VideoIdsTests
{
    [Test]
    [Arguments("dQw4w9WgXcQ")]
    [Arguments("abc_DEF-123")]
    [Arguments("00000000000")]
    public async Task IsValid_ElevenAllowedChars_ReturnsTrue(string id)
    {
        await Assert.That(VideoIds.IsValid(id)).IsTrue();
    }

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
        await Assert.That(VideoIds.IsValid(id)).IsFalse();
    }

    [Test]
    public async Task Normalize_TrimsWhitespace()
    {
        var (valid, invalid) = VideoIds.Normalize(["  dQw4w9WgXcQ\t", "\nabc_DEF-123 "]);

        await Assert.That(valid).IsEquivalentTo(new[] { "dQw4w9WgXcQ", "abc_DEF-123" });
        await Assert.That(invalid).IsEmpty();
    }

    [Test]
    public async Task Normalize_DedupesPreservingFirstSeenOrder()
    {
        var (valid, _) = VideoIds.Normalize(["bbbbbbbbbbb", "aaaaaaaaaaa", "bbbbbbbbbbb", " aaaaaaaaaaa", "ccccccccccc"]);

        await Assert.That(valid).IsEquivalentTo(new[] { "bbbbbbbbbbb", "aaaaaaaaaaa", "ccccccccccc" }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Normalize_CollectsInvalidIds()
    {
        var (valid, invalid) = VideoIds.Normalize(["short", "aaaaaaaaaaa", "waytoolongid123", "bad!bad!bad"]);

        await Assert.That(valid).IsEquivalentTo(new[] { "aaaaaaaaaaa" });
        await Assert.That(invalid).IsEquivalentTo(new[] { "short", "waytoolongid123", "bad!bad!bad" });
    }

    [Test]
    public async Task Normalize_Empty_ReturnsEmpty()
    {
        var (valid, invalid) = VideoIds.Normalize([]);

        await Assert.That(valid).IsEmpty();
        await Assert.That(invalid).IsEmpty();
    }
}
