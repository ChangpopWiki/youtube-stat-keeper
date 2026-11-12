using YoutubeStatKeeper.Service.VideoSource;

namespace YoutubeStatKeeper.Tests.VideoSource;

/// <summary>
/// <see cref="TextVideoIdSource"/>의 평문 목록 해석을 검증하는 테스트입니다.
/// </summary>
public class TextVideoIdSourceTests
{
    /// <summary>
    /// 콤마와 줄바꿈으로 나누고 공백과 빈 항목을 버리는지 확인합니다.
    /// </summary>
    /// <param name="input">평문 목록.</param>
    /// <param name="expected">기대하는 항목.</param>
    [Test]
    [Arguments("a,b\nc\nd, e", new[] { "a", "b", "c", "d", "e" })]
    [Arguments("", new string[0])]
    [Arguments("   ", new string[0])]
    [Arguments("  abc  ", new[] { "abc" })]
    [Arguments("a\nb\nc", new[] { "a", "b", "c" })]
    [Arguments("a,b, c , d", new[] { "a", "b", "c", "d" })]
    [Arguments("a\r\nb\r\nc", new[] { "a", "b", "c" })]
    [Arguments(",,,", new string[0])]
    public async Task ParsePlainText_VariousSeparators_SplitsCorrectly(string input, string[] expected)
    {
        // Act
        // 평문을 나눕니다.
        IReadOnlyList<string> result = TextVideoIdSource.ParsePlainText(input);

        // Assert
        // 기대한 항목만 남아야 합니다.
        await Assert.That(result).IsEquivalentTo(expected);
    }

    /// <summary>
    /// 빈 문자열이면 빈 목록을 돌려주는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ParsePlainText_EmptyString_ReturnsEmpty()
    {
        // Act
        // 빈 문자열을 나눕니다.
        IReadOnlyList<string> result = TextVideoIdSource.ParsePlainText(string.Empty);

        // Assert
        // 항목이 없어야 합니다.
        await Assert.That(result).IsEmpty();
    }
}
