using System.Net;
using System.Web;
using Microsoft.Extensions.Options;
using RichardSzalay.MockHttp;
using YoutubeStatKeeper.Core.VideoSource;

namespace YoutubeStatKeeper.Tests.VideoSource;

public class CargoVideoIdSourceTests
{
    private const string BaseUrl = "https://wiki.example.com/w/api.php?action=cargoquery&tables=T&fields=T.F&limit=500";

    private static CargoVideoIdSource CreateSource(MockHttpMessageHandler mockHttp, string url = BaseUrl) =>
        new(mockHttp.ToHttpClient(), Options.Create(new VideoSourceOptions { Type = VideoSourceType.Cargo, Url = url }));

    private static string Page(params string?[] values)
    {
        var rows = values.Select(v => v is null ? """{"title":{}}""" : "{\"title\":{\"F\":\"" + v + "\"}}");
        return "{\"cargoquery\":[" + string.Join(",", rows) + "]}";
    }

    private static string PageWithError() => """{"error":{"code":"internal_api_error","info":"boom"}}""";

    // ---- ParseCargoResponse ----

    [Test]
    public async Task ParseCargoResponse_ValidJson_ReturnsIdsAndRowCount()
    {
        var json = """{"cargoquery":[{"title":{"YoutubeId":"abc"}},{"title":{"YoutubeId":"def"}}]}""";
        var result = CargoVideoIdSource.ParseCargoResponse(json, "YoutubeId");
        await Assert.That(result.Ids).IsEquivalentTo(new[] { "abc", "def" });
        await Assert.That(result.RowCount).IsEqualTo(2);
    }

    [Test]
    public async Task ParseCargoResponse_EmptyCargoQuery_ReturnsEmpty()
    {
        var result = CargoVideoIdSource.ParseCargoResponse("""{"cargoquery":[]}""", "YoutubeId");
        await Assert.That(result.Ids).IsEmpty();
        await Assert.That(result.RowCount).IsEqualTo(0);
    }

    [Test]
    public async Task ParseCargoResponse_MissingCargoQuery_Throws()
    {
        await Assert.That(() => CargoVideoIdSource.ParseCargoResponse("""{"other":[]}""", "YoutubeId"))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task ParseCargoResponse_CargoQueryNotArray_Throws()
    {
        await Assert.That(() => CargoVideoIdSource.ParseCargoResponse("""{"cargoquery":"x"}""", "YoutubeId"))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task ParseCargoResponse_RootNotObject_Throws()
    {
        await Assert.That(() => CargoVideoIdSource.ParseCargoResponse("[]", "YoutubeId"))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task ParseCargoResponse_ErrorKey_Throws()
    {
        var json = """{"error":{"code":"x","info":"bad"},"cargoquery":[{"title":{"YoutubeId":"abc"}}]}""";
        await Assert.That(() => CargoVideoIdSource.ParseCargoResponse(json, "YoutubeId"))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task ParseCargoResponse_SkippedRows_AreCountedButYieldNoIds()
    {
        var json = """{"cargoquery":[{"title":{"Other":"abc"}},{"notitle":{}},{"title":{"YoutubeId":"  "}},{"title":{"YoutubeId":"ok"}}]}""";
        var result = CargoVideoIdSource.ParseCargoResponse(json, "YoutubeId");
        await Assert.That(result.RowCount).IsEqualTo(4);
        await Assert.That(result.Ids).IsEquivalentTo(new[] { "ok" });
    }

    [Test]
    public async Task ParseCargoResponse_CommaSeparated_Splits()
    {
        var json = """{"cargoquery":[{"title":{"YoutubeId":"a,b , c"}}]}""";
        var result = CargoVideoIdSource.ParseCargoResponse(json, "YoutubeId");
        await Assert.That(result.Ids).IsEquivalentTo(new[] { "a", "b", "c" });
        await Assert.That(result.RowCount).IsEqualTo(1);
    }

    [Test]
    public async Task ParseCargoResponse_TrimsWhitespace()
    {
        var json = """{"cargoquery":[{"title":{"YoutubeId":"  abc  "}}]}""";
        var result = CargoVideoIdSource.ParseCargoResponse(json, "YoutubeId");
        await Assert.That(result.Ids).IsEquivalentTo(new[] { "abc" });
    }

    // ---- ValidateUrl / CargoQuery ----

    [Test]
    public async Task ValidateUrl_ValidUrl_ReturnsNull()
    {
        await Assert.That(CargoVideoIdSource.ValidateUrl(BaseUrl)).IsNull();
    }

    [Test]
    [Arguments("https://wiki.example.com/w/api.php?tables=T&fields=T.F")]
    [Arguments("https://wiki.example.com/w/api.php?action=query&tables=T&fields=T.F")]
    [Arguments("https://wiki.example.com/w/api.php?action=cargoquery&tables=T")]
    [Arguments("/w/api.php?action=cargoquery&tables=T&fields=T.F")]
    [Arguments("not a url")]
    public async Task ValidateUrl_InvalidUrl_ReturnsError(string url)
    {
        await Assert.That(CargoVideoIdSource.ValidateUrl(url)).IsNotNull();
    }

    [Test]
    public async Task Parse_InvalidUrl_ThrowsInvalidOperation()
    {
        await Assert.That(() => CargoQuery.Parse("https://wiki.example.com/w/api.php?tables=T&fields=T.F"))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task Parse_NoAlias_ResultKeyIsFieldAfterLastDot()
    {
        var query = CargoQuery.Parse("https://wiki.example.com/w/api.php?action=cargoquery&tables=T&fields=T.YoutubeId,T.Other");
        await Assert.That(query.ResultKey).IsEqualTo("YoutubeId");
    }

    [Test]
    public async Task Parse_Alias_ResultKeyIsAliasAndOrderByIsExpression()
    {
        var query = CargoQuery.Parse("https://wiki.example.com/w/api.php?action=cargoquery&tables=T&fields=T.Id%3Dvid");
        var built = HttpUtility.ParseQueryString(new Uri(query.BuildPageUrl(0)).Query);

        await Assert.That(query.ResultKey).IsEqualTo("vid");
        await Assert.That(built["order_by"]).IsEqualTo("T.Id");
    }

    [Test]
    public async Task Parse_MissingOrderBy_AddsFirstFieldAndForcesJson()
    {
        var query = CargoQuery.Parse("https://wiki.example.com/w/api.php?action=cargoquery&tables=T&fields=T.F,T.G&format=xml");
        var built = HttpUtility.ParseQueryString(new Uri(query.BuildPageUrl(0)).Query);

        await Assert.That(built["order_by"]).IsEqualTo("T.F");
        await Assert.That(built["format"]).IsEqualTo("json");
    }

    [Test]
    public async Task Parse_ExistingOrderBy_IsPreserved()
    {
        var query = CargoQuery.Parse("https://wiki.example.com/w/api.php?action=cargoquery&tables=T&fields=T.F&order_by=T.G+DESC");
        var built = HttpUtility.ParseQueryString(new Uri(query.BuildPageUrl(0)).Query);

        await Assert.That(built["order_by"]).IsEqualTo("T.G DESC");
    }

    [Test]
    [Arguments("&limit=100", "100")]
    [Arguments("", "500")]
    [Arguments("&limit=abc", "500")]
    [Arguments("&limit=0", "500")]
    [Arguments("&limit=-5", "500")]
    public async Task Parse_Limit_DefaultsWhenMissingOrInvalid(string suffix, string expected)
    {
        var query = CargoQuery.Parse("https://wiki.example.com/w/api.php?action=cargoquery&tables=T&fields=T.F" + suffix);
        var built = HttpUtility.ParseQueryString(new Uri(query.BuildPageUrl(0)).Query);

        await Assert.That(built["limit"]).IsEqualTo(expected);
    }

    [Test]
    [Arguments("", 0)]
    [Arguments("&offset=20", 20)]
    [Arguments("&offset=abc", 0)]
    [Arguments("&offset=-3", 0)]
    public async Task Parse_StartOffset(string suffix, int expected)
    {
        var query = CargoQuery.Parse("https://wiki.example.com/w/api.php?action=cargoquery&tables=T&fields=T.F" + suffix);
        await Assert.That(query.StartOffset).IsEqualTo(expected);
    }

    [Test]
    public async Task BuildPageUrl_ReplacesOffset()
    {
        var query = CargoQuery.Parse(BaseUrl + "&offset=10");

        var url = new Uri(query.BuildPageUrl(40));
        var built = HttpUtility.ParseQueryString(url.Query);

        await Assert.That(url.GetLeftPart(UriPartial.Path)).IsEqualTo("https://wiki.example.com/w/api.php");
        await Assert.That(built.GetValues("offset")).IsEquivalentTo(new[] { "40" });
        await Assert.That(built["action"]).IsEqualTo("cargoquery");
        await Assert.That(built["tables"]).IsEqualTo("T");
        await Assert.That(built["fields"]).IsEqualTo("T.F");
    }

    [Test]
    public async Task BuildPageUrl_KoreanTableName_RoundTrips()
    {
        var query = CargoQuery.Parse(
            "https://wiki.example.com/w/api.php?action=cargoquery&tables=%EC%9C%A0%ED%8A%9C%EB%B8%8C%EC%98%81%EC%83%81&fields=T.F");

        var built = HttpUtility.ParseQueryString(new Uri(query.BuildPageUrl(0)).Query);

        await Assert.That(built["tables"]).IsEqualTo("유튜브영상");
    }

    // ---- GetTrackedVideoIdsAsync ----

    [Test]
    public async Task GetTrackedVideoIdsAsync_SinglePageThenEmpty_ReturnsIds()
    {
        var mockHttp = new MockHttpMessageHandler();
        mockHttp.Expect("*").WithQueryString("offset", "0").Respond("application/json", Page("a", "b"));
        mockHttp.Expect("*").WithQueryString("offset", "2").Respond("application/json", Page());

        var result = await CreateSource(mockHttp).GetTrackedVideoIdsAsync();

        await Assert.That(result).IsEquivalentTo(new[] { "a", "b" });
        mockHttp.VerifyNoOutstandingExpectation();
    }

    [Test]
    public async Task GetTrackedVideoIdsAsync_EmptyFirstPage_ReturnsEmpty()
    {
        var mockHttp = new MockHttpMessageHandler();
        mockHttp.When("*").Respond("application/json", Page());

        var result = await CreateSource(mockHttp).GetTrackedVideoIdsAsync();

        await Assert.That(result).IsEmpty();
    }

    [Test]
    public async Task GetTrackedVideoIdsAsync_ServerCapsBelowLimit_AdvancesByRowCount()
    {
        var offsets = new List<string>();
        var pages = new Queue<string>([Page("a", "b", "c"), Page("d", "e", "f"), Page()]);
        var mockHttp = new MockHttpMessageHandler();
        mockHttp.When("*").Respond(req =>
        {
            offsets.Add(HttpUtility.ParseQueryString(req.RequestUri!.Query)["offset"] ?? "");
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(pages.Dequeue(), System.Text.Encoding.UTF8, "application/json")
            };
        });

        var result = await CreateSource(mockHttp).GetTrackedVideoIdsAsync();

        await Assert.That(result).IsEquivalentTo(new[] { "a", "b", "c", "d", "e", "f" });
        await Assert.That(offsets).IsEquivalentTo(new[] { "0", "3", "6" });
    }

    [Test]
    public async Task GetTrackedVideoIdsAsync_RowWithEmptyField_StillAdvancesByRowCount()
    {
        var offsets = new List<string>();
        var pages = new Queue<string>([Page("a", "", "c"), Page()]);
        var mockHttp = new MockHttpMessageHandler();
        mockHttp.When("*").Respond(req =>
        {
            offsets.Add(HttpUtility.ParseQueryString(req.RequestUri!.Query)["offset"] ?? "");
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(pages.Dequeue(), System.Text.Encoding.UTF8, "application/json")
            };
        });

        var result = await CreateSource(mockHttp).GetTrackedVideoIdsAsync();

        await Assert.That(result).IsEquivalentTo(new[] { "a", "c" });
        await Assert.That(offsets).IsEquivalentTo(new[] { "0", "3" });
    }

    [Test]
    public async Task GetTrackedVideoIdsAsync_StartOffsetFromUrl_IsUsed()
    {
        var mockHttp = new MockHttpMessageHandler();
        mockHttp.Expect("*").WithQueryString("offset", "20").Respond("application/json", Page("a"));
        mockHttp.Expect("*").WithQueryString("offset", "21").Respond("application/json", Page());

        var result = await CreateSource(mockHttp, BaseUrl + "&offset=20").GetTrackedVideoIdsAsync();

        await Assert.That(result).IsEquivalentTo(new[] { "a" });
        mockHttp.VerifyNoOutstandingExpectation();
    }

    [Test]
    public async Task GetTrackedVideoIdsAsync_ErrorOnSecondPage_Throws()
    {
        var mockHttp = new MockHttpMessageHandler();
        mockHttp.Expect("*").WithQueryString("offset", "0").Respond("application/json", Page("a", "b"));
        mockHttp.Expect("*").WithQueryString("offset", "2").Respond("application/json", PageWithError());

        await Assert.That(async () => await CreateSource(mockHttp).GetTrackedVideoIdsAsync())
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task GetTrackedVideoIdsAsync_HttpError_Throws()
    {
        var mockHttp = new MockHttpMessageHandler();
        mockHttp.When("*").Respond(HttpStatusCode.InternalServerError);

        await Assert.That(async () => await CreateSource(mockHttp).GetTrackedVideoIdsAsync())
            .Throws<HttpRequestException>();
    }

    [Test]
    public async Task GetTrackedVideoIdsAsync_NeverEndingPages_ThrowsAfterMaxPages()
    {
        var calls = 0;
        var mockHttp = new MockHttpMessageHandler();
        mockHttp.When("*").Respond(_ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(Page("a"), System.Text.Encoding.UTF8, "application/json")
            };
        });

        await Assert.That(async () => await CreateSource(mockHttp).GetTrackedVideoIdsAsync())
            .Throws<InvalidOperationException>();
        await Assert.That(calls).IsEqualTo(CargoVideoIdSource.MaxPages);
    }
}
