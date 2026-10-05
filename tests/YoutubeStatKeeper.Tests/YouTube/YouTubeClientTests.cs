using Microsoft.Extensions.Options;
using YoutubeStatKeeper.Core.YouTube;

namespace YoutubeStatKeeper.Tests.YouTube;

public class YouTubeClientTests
{
    [Test]
    [Arguments(null, 0)]
    [Arguments("", 0)]
    [Arguments("PT1H2M3S", 3723)]
    [Arguments("PT0S", 0)]
    [Arguments("PT1M", 60)]
    [Arguments("PT2H", 7200)]
    [Arguments("invalid", 0)]
    [Arguments("P1D", 86400)]
    public async Task ParseDuration_Various(string? input, int expected)
    {
        var result = YouTubeClient.ParseDuration(input);
        await Assert.That(result).IsEqualTo(expected);
    }

    [Test]
    public async Task JoinRegions_Null_ReturnsNull()
    {
        await Assert.That(YouTubeClient.JoinRegions(null)).IsNull();
    }

    [Test]
    public async Task JoinRegions_Unsorted_ReturnsSortedCommaSeparated()
    {
        await Assert.That(YouTubeClient.JoinRegions(["US", "KR", "JP"])).IsEqualTo("JP,KR,US");
    }

    [Test]
    [Arguments("")]
    [Arguments("   ")]
    public async Task Constructor_BlankApiKey_Throws(string key)
    {
        await Assert.That(() => new YouTubeClient(Options.Create(new YouTubeOptions { ApiKey = key })))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task Constructor_ValidApiKey_Constructs()
    {
        var client = new YouTubeClient(Options.Create(new YouTubeOptions { ApiKey = "dummy" }));
        await Assert.That(client).IsNotNull();
    }
}
