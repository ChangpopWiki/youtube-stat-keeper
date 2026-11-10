using Microsoft.Extensions.Options;
using YoutubeStatKeeper.Core.YouTube;

namespace YoutubeStatKeeper.Tests.YouTube;

/// <summary>
/// <see cref="YouTubeClient"/>의 생성과 응답 값 변환을 검증하는 테스트입니다.
/// </summary>
public class YouTubeClientTests
{
    /// <summary>
    /// ISO 8601 기간을 초로 바꾸고, 값이 없거나 잘못되면 0을 돌려주는지 확인합니다.
    /// </summary>
    /// <param name="input">API가 준 영상 길이.</param>
    /// <param name="expected">기대하는 초.</param>
    [Test]
    [Arguments(null, 0)]
    [Arguments("", 0)]
    [Arguments("PT1H2M3S", 3723)]
    [Arguments("PT0S", 0)]
    [Arguments("PT1M", 60)]
    [Arguments("PT2H", 7200)]
    [Arguments("invalid", 0)]
    [Arguments("P1D", 86400)]
    public async Task ParseDuration_VariousInputs_ReturnsSeconds(string? input, int expected)
    {
        // Act
        // 기간을 초로 바꿉니다.
        int result = YouTubeClient.ParseDuration(input);

        // Assert
        // 기대한 초여야 합니다.
        await Assert.That(result).IsEqualTo(expected);
    }

    /// <summary>
    /// 국가 코드 목록이 없으면 null을 돌려주는지 확인합니다.
    /// </summary>
    [Test]
    public async Task JoinRegions_Null_ReturnsNull()
    {
        // Act & Assert
        // null이어야 합니다.
        await Assert.That(YouTubeClient.JoinRegions(null)).IsNull();
    }

    /// <summary>
    /// 국가 코드를 정렬해 콤마로 잇는지 확인합니다.
    /// </summary>
    [Test]
    public async Task JoinRegions_Unsorted_ReturnsSortedCommaSeparated()
    {
        // Act & Assert
        // 정렬해 이은 문자열이어야 합니다.
        await Assert.That(YouTubeClient.JoinRegions(["US", "KR", "JP"])).IsEqualTo("JP,KR,US");
    }

    /// <summary>
    /// API 키가 비어 있으면 생성자가 실패하는지 확인합니다.
    /// </summary>
    /// <param name="apiKey">빈 API 키.</param>
    [Test]
    [Arguments("")]
    [Arguments("   ")]
    public async Task Constructor_BlankApiKey_Throws(string apiKey)
    {
        // Act & Assert
        // 빈 키로 만들면 예외가 나야 합니다.
        await Assert.That(() => new YouTubeClient(Options.Create(new YouTubeOptions { ApiKey = apiKey })))
            .Throws<InvalidOperationException>();
    }

    /// <summary>
    /// API 키가 있으면 클라이언트를 만드는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Constructor_ValidApiKey_Constructs()
    {
        // Act
        // 키를 넣어 만듭니다.
        using var client = new YouTubeClient(Options.Create(new YouTubeOptions { ApiKey = "dummy" }));

        // Assert
        // 만들어져야 합니다.
        await Assert.That(client).IsNotNull();
    }
}
