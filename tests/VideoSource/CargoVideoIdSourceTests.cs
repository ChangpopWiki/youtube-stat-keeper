using System.Collections.Specialized;
using System.Net;
using System.Text;
using System.Web;
using Microsoft.Extensions.Options;
using RichardSzalay.MockHttp;
using YoutubeStatKeeper.Service.VideoSource;

namespace YoutubeStatKeeper.Tests.VideoSource;

/// <summary>
/// <see cref="CargoVideoIdSource"/>와 <see cref="CargoQuery"/>의 응답 해석, URL 해석, 페이징을 검증하는 테스트입니다.
/// </summary>
public class CargoVideoIdSourceTests
{
    // 테스트용 cargoquery URL
    private const string BaseUrl = "https://wiki.example.com/w/api.php?action=cargoquery&tables=T&fields=T.F&limit=500";
    private const string MinimalUrl = "https://wiki.example.com/w/api.php?action=cargoquery&tables=T&fields=T.F";

    /// <summary>
    /// 가짜 HTTP 처리기로 요청하는 Cargo 소스를 만듭니다.
    /// </summary>
    /// <param name="mockHttp">가짜 HTTP 처리기.</param>
    /// <param name="url">설정할 cargoquery URL.</param>
    /// <returns>Cargo 소스.</returns>
    private static CargoVideoIdSource CreateSource(MockHttpMessageHandler mockHttp, string url = BaseUrl) =>
        new(mockHttp.ToHttpClient(), Options.Create(new VideoSourceOptions { Type = VideoSourceType.Cargo, Url = url }));

    /// <summary>
    /// 필드 F에 값을 담은 cargoquery 응답 페이지를 만듭니다.
    /// </summary>
    /// <param name="values">행마다 넣을 값. null이면 title이 빈 행입니다.</param>
    /// <returns>응답 JSON.</returns>
    private static string Page(params string?[] values)
    {
        IEnumerable<string> rows = values.Select(v => v is null ? """{"title":{}}""" : "{\"title\":{\"F\":\"" + v + "\"}}");
        return "{\"cargoquery\":[" + string.Join(",", rows) + "]}";
    }

    /// <summary>
    /// MediaWiki API 오류 응답을 만듭니다.
    /// </summary>
    /// <returns>오류 응답 JSON.</returns>
    private static string PageWithError() => """{"error":{"code":"internal_api_error","info":"boom"}}""";

    /// <summary>
    /// JSON 본문을 담은 200 응답을 만듭니다.
    /// </summary>
    /// <param name="body">응답 JSON.</param>
    /// <returns>HTTP 응답.</returns>
    private static HttpResponseMessage JsonResponse(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    /// <summary>
    /// 요청마다 offset을 기록하며 페이지를 차례로 돌려주는 가짜 HTTP 처리기를 만듭니다.
    /// </summary>
    /// <param name="pages">차례로 돌려줄 페이지.</param>
    /// <param name="offsets">요청받은 offset을 쌓을 목록.</param>
    /// <returns>가짜 HTTP 처리기.</returns>
    private static MockHttpMessageHandler RecordingOffsets(Queue<string> pages, List<string> offsets)
    {
        var mockHttp = new MockHttpMessageHandler();
        mockHttp.When("*").Respond(request =>
        {
            offsets.Add(HttpUtility.ParseQueryString(request.RequestUri?.Query ?? "")["offset"] ?? "");
            return JsonResponse(pages.Dequeue());
        });
        return mockHttp;
    }

    /// <summary>
    /// 쿼리가 만드는 첫 페이지 URL의 쿼리 매개변수를 읽습니다.
    /// </summary>
    /// <param name="query">해석한 쿼리.</param>
    /// <returns>첫 페이지 URL의 쿼리 매개변수.</returns>
    private static NameValueCollection FirstPageParameters(CargoQuery query) =>
        HttpUtility.ParseQueryString(new Uri(query.BuildPageUrl(0)).Query);

    /// <summary>
    /// 정상 응답에서 ID와 행 수를 읽는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ParseCargoResponse_ValidJson_ReturnsIdsAndRowCount()
    {
        // Act
        // 두 행짜리 응답을 해석합니다.
        CargoVideoIdSource.CargoPage result = CargoVideoIdSource.ParseCargoResponse(
            """{"cargoquery":[{"title":{"YoutubeId":"abc"}},{"title":{"YoutubeId":"def"}}]}""", "YoutubeId");

        // Assert
        // 두 ID와 행 수 2여야 합니다.
        await Assert.That(result.Ids).IsEquivalentTo(new[] { "abc", "def" });
        await Assert.That(result.RowCount).IsEqualTo(2);
    }

    /// <summary>
    /// 빈 행 배열이면 빈 결과를 돌려주는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ParseCargoResponse_EmptyCargoQuery_ReturnsEmpty()
    {
        // Act
        // 빈 행 배열을 해석합니다.
        CargoVideoIdSource.CargoPage result = CargoVideoIdSource.ParseCargoResponse("""{"cargoquery":[]}""", "YoutubeId");

        // Assert
        // ID도 행도 없어야 합니다.
        await Assert.That(result.Ids).IsEmpty();
        await Assert.That(result.RowCount).IsEqualTo(0);
    }

    /// <summary>
    /// 행 배열이 없으면 실패하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ParseCargoResponse_MissingCargoQuery_Throws()
    {
        // Act & Assert
        // 예외가 나야 합니다.
        await Assert.That(() => CargoVideoIdSource.ParseCargoResponse("""{"other":[]}""", "YoutubeId"))
            .Throws<InvalidOperationException>();
    }

    /// <summary>
    /// cargoquery가 배열이 아니면 실패하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ParseCargoResponse_CargoQueryNotArray_Throws()
    {
        // Act & Assert
        // 예외가 나야 합니다.
        await Assert.That(() => CargoVideoIdSource.ParseCargoResponse("""{"cargoquery":"x"}""", "YoutubeId"))
            .Throws<InvalidOperationException>();
    }

    /// <summary>
    /// 최상위가 객체가 아니면 실패하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ParseCargoResponse_RootNotObject_Throws()
    {
        // Act & Assert
        // 예외가 나야 합니다.
        await Assert.That(() => CargoVideoIdSource.ParseCargoResponse("[]", "YoutubeId"))
            .Throws<InvalidOperationException>();
    }

    /// <summary>
    /// 행이 있어도 오류 키가 있으면 실패하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ParseCargoResponse_ErrorKey_Throws()
    {
        // Arrange
        // 오류와 행이 함께 있는 응답을 준비합니다.
        string json = """{"error":{"code":"x","info":"bad"},"cargoquery":[{"title":{"YoutubeId":"abc"}}]}""";

        // Act & Assert
        // 예외가 나야 합니다.
        await Assert.That(() => CargoVideoIdSource.ParseCargoResponse(json, "YoutubeId"))
            .Throws<InvalidOperationException>();
    }

    /// <summary>
    /// 건너뛴 행도 행 수에는 들어가지만 ID는 나오지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ParseCargoResponse_SkippedRows_AreCountedButYieldNoIds()
    {
        // Act
        // 키가 다르거나, title이 없거나, 값이 빈 행이 섞인 응답을 해석합니다.
        CargoVideoIdSource.CargoPage result = CargoVideoIdSource.ParseCargoResponse(
            """{"cargoquery":[{"title":{"Other":"abc"}},{"notitle":{}},{"title":{"YoutubeId":"  "}},{"title":{"YoutubeId":"ok"}}]}""", "YoutubeId");

        // Assert
        // 행은 4개, ID는 하나여야 합니다.
        await Assert.That(result.RowCount).IsEqualTo(4);
        await Assert.That(result.Ids).IsEquivalentTo(new[] { "ok" });
    }

    /// <summary>
    /// 한 행의 콤마로 이은 값을 여러 ID로 나누는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ParseCargoResponse_CommaSeparated_Splits()
    {
        // Act
        // 콤마로 이은 값을 해석합니다.
        CargoVideoIdSource.CargoPage result = CargoVideoIdSource.ParseCargoResponse(
            """{"cargoquery":[{"title":{"YoutubeId":"a,b , c"}}]}""", "YoutubeId");

        // Assert
        // 세 ID, 행 하나여야 합니다.
        await Assert.That(result.Ids).IsEquivalentTo(new[] { "a", "b", "c" });
        await Assert.That(result.RowCount).IsEqualTo(1);
    }

    /// <summary>
    /// 값의 앞뒤 공백을 지우는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ParseCargoResponse_SurroundingWhitespace_Trims()
    {
        // Act
        // 공백이 붙은 값을 해석합니다.
        CargoVideoIdSource.CargoPage result = CargoVideoIdSource.ParseCargoResponse(
            """{"cargoquery":[{"title":{"YoutubeId":"  abc  "}}]}""", "YoutubeId");

        // Assert
        // 공백 없는 ID여야 합니다.
        await Assert.That(result.Ids).IsEquivalentTo(new[] { "abc" });
    }

    /// <summary>
    /// 올바른 URL이면 문제없음(null)을 돌려주는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ValidateUrl_ValidUrl_ReturnsNull()
    {
        // Act & Assert
        // null이어야 합니다.
        await Assert.That(CargoVideoIdSource.ValidateUrl(BaseUrl)).IsNull();
    }

    /// <summary>
    /// action, fields가 없거나 절대 URL이 아니면 사유를 돌려주는지 확인합니다.
    /// </summary>
    /// <param name="url">잘못된 URL.</param>
    [Test]
    [Arguments("https://wiki.example.com/w/api.php?tables=T&fields=T.F")]
    [Arguments("https://wiki.example.com/w/api.php?action=query&tables=T&fields=T.F")]
    [Arguments("https://wiki.example.com/w/api.php?action=cargoquery&tables=T")]
    [Arguments("/w/api.php?action=cargoquery&tables=T&fields=T.F")]
    [Arguments("not a url")]
    public async Task ValidateUrl_InvalidUrl_ReturnsError(string url)
    {
        // Act & Assert
        // 사유가 있어야 합니다.
        await Assert.That(CargoVideoIdSource.ValidateUrl(url)).IsNotNull();
    }

    /// <summary>
    /// 잘못된 URL을 해석하면 실패하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Parse_InvalidUrl_ThrowsInvalidOperation()
    {
        // Act & Assert
        // action이 없는 URL은 예외가 나야 합니다.
        await Assert.That(() => CargoQuery.Parse("https://wiki.example.com/w/api.php?tables=T&fields=T.F"))
            .Throws<InvalidOperationException>();
    }

    /// <summary>
    /// 별칭이 없으면 첫 필드의 마지막 점 뒤를 응답 키로 쓰는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Parse_NoAlias_ResultKeyIsFieldAfterLastDot()
    {
        // Act
        // 필드가 두 개인 URL을 해석합니다.
        CargoQuery query = CargoQuery.Parse("https://wiki.example.com/w/api.php?action=cargoquery&tables=T&fields=T.YoutubeId,T.Other");

        // Assert
        // 첫 필드명이 응답 키여야 합니다.
        await Assert.That(query.ResultKey).IsEqualTo("YoutubeId");
    }

    /// <summary>
    /// 별칭이 있으면 별칭을 응답 키로, 식을 정렬 기준으로 쓰는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Parse_Alias_ResultKeyIsAliasAndOrderByIsExpression()
    {
        // Act
        // T.Id=vid 필드를 해석합니다.
        CargoQuery query = CargoQuery.Parse("https://wiki.example.com/w/api.php?action=cargoquery&tables=T&fields=T.Id%3Dvid");
        NameValueCollection parameters = FirstPageParameters(query);

        // Assert
        // 응답 키는 vid, 정렬은 T.Id여야 합니다.
        await Assert.That(query.ResultKey).IsEqualTo("vid");
        await Assert.That(parameters["order_by"]).IsEqualTo("T.Id");
    }

    /// <summary>
    /// 정렬이 없으면 첫 필드로 정렬하고, 형식을 JSON으로 고정하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Parse_MissingOrderBy_AddsFirstFieldAndForcesJson()
    {
        // Act
        // order_by 없이 format=xml인 URL을 해석합니다.
        CargoQuery query = CargoQuery.Parse("https://wiki.example.com/w/api.php?action=cargoquery&tables=T&fields=T.F,T.G&format=xml");
        NameValueCollection parameters = FirstPageParameters(query);

        // Assert
        // 첫 필드로 정렬하고 JSON이어야 합니다.
        await Assert.That(parameters["order_by"]).IsEqualTo("T.F");
        await Assert.That(parameters["format"]).IsEqualTo("json");
    }

    /// <summary>
    /// 설정된 정렬은 그대로 두는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Parse_ExistingOrderBy_IsPreserved()
    {
        // Act
        // order_by가 있는 URL을 해석합니다.
        CargoQuery query = CargoQuery.Parse("https://wiki.example.com/w/api.php?action=cargoquery&tables=T&fields=T.F&order_by=T.G+DESC");

        // Assert
        // 정렬이 그대로여야 합니다.
        await Assert.That(FirstPageParameters(query)["order_by"]).IsEqualTo("T.G DESC");
    }

    /// <summary>
    /// limit가 없거나 잘못되면 기본 페이지 크기를 쓰는지 확인합니다.
    /// </summary>
    /// <param name="suffix">URL 끝에 붙일 limit 매개변수.</param>
    /// <param name="expected">기대하는 limit.</param>
    [Test]
    [Arguments("&limit=100", "100")]
    [Arguments("", "500")]
    [Arguments("&limit=abc", "500")]
    [Arguments("&limit=0", "500")]
    [Arguments("&limit=-5", "500")]
    public async Task Parse_Limit_DefaultsWhenMissingOrInvalid(string suffix, string expected)
    {
        // Act
        // limit를 바꿔 가며 해석합니다.
        CargoQuery query = CargoQuery.Parse(MinimalUrl + suffix);

        // Assert
        // 기대한 limit여야 합니다.
        await Assert.That(FirstPageParameters(query)["limit"]).IsEqualTo(expected);
    }

    /// <summary>
    /// offset이 양수일 때만 시작 offset으로 쓰는지 확인합니다.
    /// </summary>
    /// <param name="suffix">URL 끝에 붙일 offset 매개변수.</param>
    /// <param name="expected">기대하는 시작 offset.</param>
    [Test]
    [Arguments("", 0)]
    [Arguments("&offset=20", 20)]
    [Arguments("&offset=abc", 0)]
    [Arguments("&offset=-3", 0)]
    public async Task Parse_Offset_UsesOnlyPositiveStartOffset(string suffix, int expected)
    {
        // Act
        // offset을 바꿔 가며 해석합니다.
        CargoQuery query = CargoQuery.Parse(MinimalUrl + suffix);

        // Assert
        // 기대한 시작 offset이어야 합니다.
        await Assert.That(query.StartOffset).IsEqualTo(expected);
    }

    /// <summary>
    /// 페이지 URL이 offset만 바꾸고 나머지 매개변수와 경로를 지키는지 확인합니다.
    /// </summary>
    [Test]
    public async Task BuildPageUrl_NewOffset_ReplacesOnlyOffset()
    {
        // Arrange
        // offset=10인 URL을 해석합니다.
        CargoQuery query = CargoQuery.Parse(BaseUrl + "&offset=10");

        // Act
        // offset 40의 페이지 URL을 만듭니다.
        var url = new Uri(query.BuildPageUrl(40));
        NameValueCollection parameters = HttpUtility.ParseQueryString(url.Query);

        // Assert
        // 경로와 나머지 매개변수는 그대로이고 offset만 40이어야 합니다.
        await Assert.That(url.GetLeftPart(UriPartial.Path)).IsEqualTo("https://wiki.example.com/w/api.php");
        await Assert.That(parameters.GetValues("offset")).IsEquivalentTo(new[] { "40" });
        await Assert.That(parameters["action"]).IsEqualTo("cargoquery");
        await Assert.That(parameters["tables"]).IsEqualTo("T");
        await Assert.That(parameters["fields"]).IsEqualTo("T.F");
    }

    /// <summary>
    /// 한글 테이블 이름이 페이지 URL에서 깨지지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task BuildPageUrl_KoreanTableName_RoundTrips()
    {
        // Arrange
        // 한글 테이블 이름을 인코딩한 URL을 해석합니다.
        CargoQuery query = CargoQuery.Parse(
            "https://wiki.example.com/w/api.php?action=cargoquery&tables=%EC%9C%A0%ED%8A%9C%EB%B8%8C%EC%98%81%EC%83%81&fields=T.F");

        // Act & Assert
        // 페이지 URL에서 같은 이름으로 읽혀야 합니다.
        await Assert.That(FirstPageParameters(query)["tables"]).IsEqualTo("유튜브영상");
    }

    /// <summary>
    /// 빈 페이지가 나올 때까지 읽고 ID를 돌려주는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetTrackedVideoIdsAsync_SinglePageThenEmpty_ReturnsIds()
    {
        // Arrange
        // 첫 페이지 두 행, 다음 페이지는 비게 준비합니다.
        var mockHttp = new MockHttpMessageHandler();
        mockHttp.Expect("*").WithQueryString("offset", "0").Respond("application/json", Page("a", "b"));
        mockHttp.Expect("*").WithQueryString("offset", "2").Respond("application/json", Page());

        // Act
        // ID를 가져옵니다.
        IReadOnlyList<string> result = await CreateSource(mockHttp).GetTrackedVideoIdsAsync();

        // Assert
        // 두 ID를 받고 두 페이지를 모두 요청해야 합니다.
        await Assert.That(result).IsEquivalentTo(new[] { "a", "b" });
        mockHttp.VerifyNoOutstandingExpectation();
    }

    /// <summary>
    /// 첫 페이지가 비면 빈 목록을 돌려주는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetTrackedVideoIdsAsync_EmptyFirstPage_ReturnsEmpty()
    {
        // Arrange
        // 항상 빈 페이지를 돌려주게 합니다.
        var mockHttp = new MockHttpMessageHandler();
        mockHttp.When("*").Respond("application/json", Page());

        // Act
        // ID를 가져옵니다.
        IReadOnlyList<string> result = await CreateSource(mockHttp).GetTrackedVideoIdsAsync();

        // Assert
        // 비어 있어야 합니다.
        await Assert.That(result).IsEmpty();
    }

    /// <summary>
    /// 서버가 limit보다 적게 주면 받은 행 수만큼 offset을 넘기는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetTrackedVideoIdsAsync_ServerCapsBelowLimit_AdvancesByRowCount()
    {
        // Arrange
        // 세 행씩 두 페이지 뒤에 빈 페이지를 주게 합니다.
        var offsets = new List<string>();
        MockHttpMessageHandler mockHttp = RecordingOffsets(
            new Queue<string>([Page("a", "b", "c"), Page("d", "e", "f"), Page()]), offsets);

        // Act
        // ID를 가져옵니다.
        IReadOnlyList<string> result = await CreateSource(mockHttp).GetTrackedVideoIdsAsync();

        // Assert
        // 모든 ID를 받고 offset이 3씩 넘어가야 합니다.
        await Assert.That(result).IsEquivalentTo(new[] { "a", "b", "c", "d", "e", "f" });
        await Assert.That(offsets).IsEquivalentTo(new[] { "0", "3", "6" });
    }

    /// <summary>
    /// 값이 빈 행도 offset 계산에는 넣는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetTrackedVideoIdsAsync_RowWithEmptyField_StillAdvancesByRowCount()
    {
        // Arrange
        // 가운데 행이 빈 세 행짜리 페이지를 주게 합니다.
        var offsets = new List<string>();
        MockHttpMessageHandler mockHttp = RecordingOffsets(new Queue<string>([Page("a", "", "c"), Page()]), offsets);

        // Act
        // ID를 가져옵니다.
        IReadOnlyList<string> result = await CreateSource(mockHttp).GetTrackedVideoIdsAsync();

        // Assert
        // 빈 값은 빠지지만 offset은 3 넘어가야 합니다.
        await Assert.That(result).IsEquivalentTo(new[] { "a", "c" });
        await Assert.That(offsets).IsEquivalentTo(new[] { "0", "3" });
    }

    /// <summary>
    /// URL의 offset부터 읽기 시작하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetTrackedVideoIdsAsync_StartOffsetFromUrl_IsUsed()
    {
        // Arrange
        // offset 20과 21의 요청만 기대합니다.
        var mockHttp = new MockHttpMessageHandler();
        mockHttp.Expect("*").WithQueryString("offset", "20").Respond("application/json", Page("a"));
        mockHttp.Expect("*").WithQueryString("offset", "21").Respond("application/json", Page());

        // Act
        // offset=20인 URL로 ID를 가져옵니다.
        IReadOnlyList<string> result = await CreateSource(mockHttp, BaseUrl + "&offset=20").GetTrackedVideoIdsAsync();

        // Assert
        // ID를 받고 기대한 요청을 모두 보내야 합니다.
        await Assert.That(result).IsEquivalentTo(new[] { "a" });
        mockHttp.VerifyNoOutstandingExpectation();
    }

    /// <summary>
    /// 두 번째 페이지가 API 오류면 실패하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetTrackedVideoIdsAsync_ErrorOnSecondPage_Throws()
    {
        // Arrange
        // 두 번째 페이지에서 오류를 돌려주게 합니다.
        var mockHttp = new MockHttpMessageHandler();
        mockHttp.Expect("*").WithQueryString("offset", "0").Respond("application/json", Page("a", "b"));
        mockHttp.Expect("*").WithQueryString("offset", "2").Respond("application/json", PageWithError());

        // Act & Assert
        // 예외가 나야 합니다.
        await Assert.That(async () => await CreateSource(mockHttp).GetTrackedVideoIdsAsync())
            .Throws<InvalidOperationException>();
    }

    /// <summary>
    /// HTTP 오류면 실패하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetTrackedVideoIdsAsync_HttpError_Throws()
    {
        // Arrange
        // 500을 돌려주게 합니다.
        var mockHttp = new MockHttpMessageHandler();
        mockHttp.When("*").Respond(HttpStatusCode.InternalServerError);

        // Act & Assert
        // 예외가 나야 합니다.
        await Assert.That(async () => await CreateSource(mockHttp).GetTrackedVideoIdsAsync())
            .Throws<HttpRequestException>();
    }

    /// <summary>
    /// 페이지가 끝나지 않으면 상한까지만 요청하고 실패하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetTrackedVideoIdsAsync_NeverEndingPages_ThrowsAfterMaxPages()
    {
        // Arrange
        // 항상 한 행짜리 페이지를 주며 요청 수를 셉니다.
        int calls = 0;
        var mockHttp = new MockHttpMessageHandler();
        mockHttp.When("*").Respond(_ =>
        {
            calls++;
            return JsonResponse(Page("a"));
        });

        // Act
        // 예외로 끝나야 합니다.
        await Assert.That(async () => await CreateSource(mockHttp).GetTrackedVideoIdsAsync())
            .Throws<InvalidOperationException>();

        // Assert
        // 상한만큼만 요청해야 합니다.
        await Assert.That(calls).IsEqualTo(CargoVideoIdSource.MaxPages);
    }
}
