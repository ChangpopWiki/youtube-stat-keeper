using System.Net;
using Microsoft.Extensions.Configuration;
using RichardSzalay.MockHttp;
using YoutubeStatKeeper.Core.VideoSource;

namespace YoutubeStatKeeper.Tests.VideoSource;

public class CargoVideoIdSourceTests
{
    [Test]
    public async Task ParseCargoResponse_ValidJson_ReturnsIds()
    {
        var json = """{"cargoquery":[{"title":{"YoutubeId":"abc"}},{"title":{"YoutubeId":"def"}}]}""";
        var result = CargoVideoIdSource.ParseCargoResponse(json, "YoutubeId");
        await Assert.That(result).IsEquivalentTo(new[] { "abc", "def" });
    }

    [Test]
    public async Task ParseCargoResponse_EmptyCargoQuery_ReturnsEmpty()
    {
        var json = """{"cargoquery":[]}""";
        var result = CargoVideoIdSource.ParseCargoResponse(json, "YoutubeId");
        await Assert.That(result).IsEmpty();
    }

    [Test]
    public async Task ParseCargoResponse_MissingCargoQuery_ReturnsEmpty()
    {
        var json = """{"other":[]}""";
        var result = CargoVideoIdSource.ParseCargoResponse(json, "YoutubeId");
        await Assert.That(result).IsEmpty();
    }

    [Test]
    public async Task ParseCargoResponse_MissingField_Skips()
    {
        var json = """{"cargoquery":[{"title":{"Other":"abc"}},{"title":{"YoutubeId":"ok"}}]}""";
        var result = CargoVideoIdSource.ParseCargoResponse(json, "YoutubeId");
        await Assert.That(result).IsEquivalentTo(new[] { "ok" });
    }

    [Test]
    public async Task ParseCargoResponse_MissingTitle_Skips()
    {
        var json = """{"cargoquery":[{"notitle":{}}]}""";
        var result = CargoVideoIdSource.ParseCargoResponse(json, "YoutubeId");
        await Assert.That(result).IsEmpty();
    }

    [Test]
    public async Task ParseCargoResponse_CommaSeparated_Splits()
    {
        var json = """{"cargoquery":[{"title":{"YoutubeId":"a,b , c"}}]}""";
        var result = CargoVideoIdSource.ParseCargoResponse(json, "YoutubeId");
        await Assert.That(result).IsEquivalentTo(new[] { "a", "b", "c" });
    }

    [Test]
    public async Task ParseCargoResponse_TrimsWhitespace()
    {
        var json = """{"cargoquery":[{"title":{"YoutubeId":"  abc  "}}]}""";
        var result = CargoVideoIdSource.ParseCargoResponse(json, "YoutubeId");
        await Assert.That(result).IsEquivalentTo(new[] { "abc" });
    }

    [Test]
    [Arguments("https://wiki.example.com/w/api.php?action=cargoquery&tables=Videos&fields=Videos.YoutubeId", "YoutubeId")]
    [Arguments("https://wiki.example.com/w/api.php?fields=YoutubeId", "YoutubeId")]
    [Arguments("https://wiki.example.com/w/api.php?fields=MyTable.YoutubeId,Other", "YoutubeId")]
    [Arguments("https://wiki.example.com/w/api.php?FIELDS=Videos.YoutubeId", "YoutubeId")]
    public async Task ExtractField_VariousUrls(string url, string expected)
    {
        var result = CargoVideoIdSource.ExtractField(url);
        await Assert.That(result).IsEqualTo(expected);
    }

    [Test]
    public async Task ExtractField_NoFields_ReturnsNull()
    {
        var result = CargoVideoIdSource.ExtractField("https://example.com/api?other=1");
        await Assert.That(result).IsNull();
    }

    [Test]
    public async Task ExtractField_UrlEncoded()
    {
        var url = "https://example.com/w/api.php?fields=Videos.YoutubeId%2COther&limit=10";
        var result = CargoVideoIdSource.ExtractField(url);
        await Assert.That(result).IsEqualTo("YoutubeId");
    }

    [Test]
    [Arguments("https://example.com/api?limit=500", 500)]
    [Arguments("https://example.com/api?LIMIT=100", 100)]
    [Arguments("https://example.com/api?other=1", null)]
    [Arguments("https://example.com/api?limit=abc", null)]
    public async Task ExtractLimit_Various(string url, int? expected)
    {
        var result = CargoVideoIdSource.ExtractLimit(url);
        await Assert.That(result).IsEqualTo(expected);
    }

    [Test]
    [Arguments("https://example.com/api?offset=20", 20)]
    [Arguments("https://example.com/api?OFFSET=0", 0)]
    [Arguments("https://example.com/api?other=1", null)]
    public async Task ExtractOffset_Various(string url, int? expected)
    {
        var result = CargoVideoIdSource.ExtractOffset(url);
        await Assert.That(result).IsEqualTo(expected);
    }

    [Test]
    public async Task BuildCargoUrl_NoLimitOffset_AddsBoth()
    {
        var url = "https://example.com/w/api.php?action=cargoquery&tables=T&fields=T.F";
        var result = CargoVideoIdSource.BuildCargoUrl(url, 500, 0);
        await Assert.That(result.Contains("limit=500")).IsTrue();
        await Assert.That(result.Contains("offset=0")).IsTrue();
    }

    [Test]
    public async Task BuildCargoUrl_ExistingLimit_Replaces()
    {
        var url = "https://example.com/w/api.php?action=cargoquery&limit=100&offset=20";
        var result = CargoVideoIdSource.BuildCargoUrl(url, 50, 100);
        await Assert.That(result.Contains("limit=50")).IsTrue();
        await Assert.That(result.Contains("offset=100")).IsTrue();
        await Assert.That(result.Contains("limit=100")).IsFalse();
    }

    [Test]
    public async Task BuildCargoUrl_CaseInsensitive_Replaces()
    {
        var url = "https://example.com/api?LIMIT=10&OFFSET=5";
        var result = CargoVideoIdSource.BuildCargoUrl(url, 20, 0);
        await Assert.That(result.ToLowerInvariant().Contains("limit=20")).IsTrue();
    }

    [Test]
    public async Task BuildCargoUrl_NoQuery_AddsWithQuestionMark()
    {
        var url = "https://example.com/api";
        var result = CargoVideoIdSource.BuildCargoUrl(url, 10, 5);
        await Assert.That(result).IsEqualTo("https://example.com/api?limit=10&offset=5");
    }

    [Test]
    public async Task GetTrackedVideoIdsAsync_SinglePage_ReturnsIds()
    {
        var baseUrl = "https://wiki.example.com/w/api.php?action=cargoquery&tables=T&fields=T.F&limit=10";
        var mockHttp = new MockHttpMessageHandler();
        mockHttp.When("*").Respond("application/json", """{"cargoquery":[{"title":{"F":"a"}},{"title":{"F":"b"}}]}""");

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["VideoSource:Url"] = baseUrl })
            .Build();

        var source = new CargoVideoIdSource(mockHttp.ToHttpClient(), config);
        var result = await source.GetTrackedVideoIdsAsync();
        await Assert.That(result).IsEquivalentTo(new[] { "a", "b" });
    }

    [Test]
    public async Task GetTrackedVideoIdsAsync_EmptyFirstPage_ReturnsEmpty()
    {
        var baseUrl = "https://wiki.example.com/w/api.php?action=cargoquery&tables=T&fields=T.F&limit=10";
        var mockHttp = new MockHttpMessageHandler();
        mockHttp.When("*").Respond("application/json", """{"cargoquery":[]}""");

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["VideoSource:Url"] = baseUrl })
            .Build();

        var source = new CargoVideoIdSource(mockHttp.ToHttpClient(), config);
        var result = await source.GetTrackedVideoIdsAsync();
        await Assert.That(result).IsEmpty();
    }

    [Test]
    public async Task GetTrackedVideoIdsAsync_HttpError_Throws()
    {
        var baseUrl = "https://wiki.example.com/w/api.php?action=cargoquery&tables=T&fields=T.F&limit=10";
        var mockHttp = new MockHttpMessageHandler();
        mockHttp.When("*").Respond(HttpStatusCode.InternalServerError);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["VideoSource:Url"] = baseUrl })
            .Build();

        var source = new CargoVideoIdSource(mockHttp.ToHttpClient(), config);
        await Assert.That(async () => await source.GetTrackedVideoIdsAsync()).ThrowsException();
    }
}
