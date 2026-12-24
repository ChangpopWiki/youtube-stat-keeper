using Google.Apis.YouTube.v3.Data;
using Microsoft.Extensions.Options;
using YoutubeStatKeeper.Service.YouTube;

namespace YoutubeStatKeeper.Tests.YouTube;

/// <summary>
/// <see cref="YouTubeClient"/>의 생성과 응답 값 변환을 검증하는 테스트입니다.
/// </summary>
public class YouTubeClientTests
{
    /// <summary>
    /// ISO 8601 기간을 초로 바꾸고, 값이 없거나 잘못되면 0을 반환하는지 확인합니다.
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
    /// 응답에 담긴 크기 가운데 가장 큰 썸네일의 URL을 고르는지 확인합니다.
    /// </summary>
    /// <param name="sizes">응답에 담긴 크기. 콤마로 잇습니다.</param>
    /// <param name="expected">기대하는 URL.</param>
    [Test]
    [Arguments("default,medium,high,standard,maxres", "https://example.com/maxres.jpg")]
    [Arguments("default,medium,high,standard", "https://example.com/standard.jpg")]
    [Arguments("default,medium,high", "https://example.com/high.jpg")]
    [Arguments("default,medium", "https://example.com/medium.jpg")]
    [Arguments("default", "https://example.com/default.jpg")]
    [Arguments("", null)]
    public async Task GetLargestThumbnailUrl_AvailableSizes_ReturnsLargest(string sizes, string? expected)
    {
        // Arrange
        // 주어진 크기만 담은 응답을 준비합니다.
        string[] available = sizes.Split(',');
        Thumbnail? Of(string size) =>
            available.Contains(size) ? new Thumbnail { Url = $"https://example.com/{size}.jpg" } : null;
        var thumbnails = new ThumbnailDetails
        {
            Default__ = Of("default"),
            Medium = Of("medium"),
            High = Of("high"),
            Standard = Of("standard"),
            Maxres = Of("maxres"),
        };

        // Act
        // 가장 큰 썸네일을 고릅니다.
        string? result = YouTubeClient.GetLargestThumbnailUrl(thumbnails);

        // Assert
        // 담긴 크기 가운데 가장 큰 것이어야 합니다.
        await Assert.That(result).IsEqualTo(expected);
    }

    /// <summary>
    /// 응답에 썸네일 정보가 없으면 null을 반환하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetLargestThumbnailUrl_NoThumbnails_ReturnsNull()
    {
        // Act & Assert
        // 고를 썸네일이 없으므로 null이어야 합니다.
        await Assert.That(YouTubeClient.GetLargestThumbnailUrl(null)).IsNull();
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
