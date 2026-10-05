using YoutubeStatKeeper.Core.VideoSource;

namespace YoutubeStatKeeper.Tests.VideoSource;

public class HttpVideoIdSourceTests
{
    [Test]
    [Arguments("a,b\nc\nd, e", new[] { "a", "b", "c", "d", "e" })]
    [Arguments("", new string[0])]
    [Arguments("   ", new string[0])]
    [Arguments("  abc  ", new[] { "abc" })]
    [Arguments("a\nb\nc", new[] { "a", "b", "c" })]
    [Arguments("a,b, c , d", new[] { "a", "b", "c", "d" })]
    [Arguments("a\r\nb\r\nc", new[] { "a", "b", "c" })]
    [Arguments(",,,", new string[0])]
    public async Task ParsePlainText_SplitsCorrectly(string input, string[] expected)
    {
        var result = HttpVideoIdSource.ParsePlainText(input);
        await Assert.That(result).IsEquivalentTo(expected);
    }

    [Test]
    public async Task ParsePlainText_EmptyString_ReturnsEmpty()
    {
        var result = HttpVideoIdSource.ParsePlainText(string.Empty);
        await Assert.That(result).IsEmpty();
    }
}
