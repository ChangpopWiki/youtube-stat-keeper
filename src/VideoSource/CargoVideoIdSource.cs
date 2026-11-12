using System.Collections.Specialized;
using System.Text.Json.Nodes;
using System.Web;
using Microsoft.Extensions.Options;

namespace YoutubeStatKeeper.Service.VideoSource;

/// <summary>
/// MediaWiki Cargo의 action=cargoquery 결과를 전부 페이징해 영상 ID 목록을 만드는 소스입니다.
/// 목록이 잘리면 빠진 영상이 모두 추적 제외로 기록되므로, 의심스러운 응답은 빈 결과가 아니라 예외로 처리합니다.
/// </summary>
/// <param name="httpClient">Cargo API를 호출할 HTTP 클라이언트.</param>
/// <param name="options">cargoquery URL을 담은 소스 설정.</param>
public class CargoVideoIdSource(HttpClient httpClient, IOptions<VideoSourceOptions> options) : IVideoIdSource
{
    /// <summary>
    /// URL에 limit가 없거나 잘못됐을 때 쓰는 페이지 크기입니다.
    /// </summary>
    internal const int DefaultLimit = 500;

    /// <summary>
    /// 무한 페이징을 막는 페이지 수 상한입니다. 넘으면 목록을 자르지 않고 실패합니다.
    /// </summary>
    internal const int MaxPages = 1000;

    // 설정된 URL을 해석한 쿼리
    private readonly CargoQuery query = CargoQuery.Parse(options.Value.Url);

    /// <summary>
    /// 설정 검증에서 cargoquery URL을 해석할 수 있는지 확인합니다.
    /// </summary>
    /// <param name="url">검사할 cargoquery URL.</param>
    /// <returns>문제가 없으면 null, 있으면 사유.</returns>
    public static string? ValidateUrl(string url)
    {
        try
        {
            CargoQuery.Parse(url);
            return null;
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message;
        }
    }

    /// <summary>
    /// 빈 페이지가 나올 때까지 cargoquery를 offset 페이징으로 호출해 영상 ID를 모읍니다.
    /// </summary>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>모든 페이지에서 모은 영상 ID.</returns>
    /// <exception cref="InvalidOperationException">페이지 수가 <see cref="MaxPages"/>를 넘었거나 응답이 비정상인 경우.</exception>
    public async Task<IReadOnlyList<string>> GetTrackedVideoIdsAsync(CancellationToken cancellationToken = default)
    {
        // 설정된 시작 offset부터 페이지를 차례로 읽습니다.
        var ids = new List<string>();
        int offset = query.StartOffset;
        for (int pages = 0; ; pages++)
        {
            // 상한을 넘으면 중단합니다(잘린 목록으로 추적 제외가 대량 기록되지 않도록).
            if (pages >= MaxPages)
                throw new InvalidOperationException($"Cargo 페이징이 {MaxPages}페이지를 넘었습니다 (offset {offset}). 목록을 자르지 않고 중단합니다.");

            // 한 페이지를 내려받아 해석합니다.
            using HttpResponseMessage response = await httpClient.GetAsync(query.BuildPageUrl(offset), cancellationToken);
            response.EnsureSuccessStatusCode();
            CargoPage page = ParseCargoResponse(await response.Content.ReadAsStringAsync(cancellationToken), query.ResultKey);

            // 빈 페이지면 끝까지 읽은 것이므로 멈춥니다.
            if (page.RowCount == 0)
                break;

            // ID를 모으고 다음 페이지로 넘어갑니다.
            // 서버가 요청한 limit보다 적게 줄 수 있으므로(최대 limit 상한 등) 실제 받은 행 수만큼 넘깁니다.
            ids.AddRange(page.Ids);
            offset += page.RowCount;
        }

        return ids;
    }

    /// <summary>
    /// cargoquery 응답 한 페이지를 해석한 결과입니다.
    /// </summary>
    /// <param name="RowCount">응답에 들어 있던 행 수(ID가 없는 행 포함).</param>
    /// <param name="Ids">행에서 읽은 영상 ID.</param>
    internal sealed record CargoPage(int RowCount, IReadOnlyList<string> Ids);

    /// <summary>
    /// cargoquery JSON 응답에서 행 수와 영상 ID를 읽습니다.
    /// </summary>
    /// <param name="json">응답 본문.</param>
    /// <param name="resultKey">각 행의 title 객체에서 ID를 읽을 키.</param>
    /// <returns>해석한 페이지.</returns>
    /// <exception cref="InvalidOperationException">응답이 JSON 객체가 아니거나, API 오류이거나, cargoquery 배열이 없는 경우.</exception>
    internal static CargoPage ParseCargoResponse(string json, string resultKey)
    {
        // 객체가 아니면 해석할 수 없으므로 실패합니다.
        if (JsonNode.Parse(json) is not JsonObject root)
            throw new InvalidOperationException("Cargo 응답이 JSON 객체가 아닙니다.");

        // 오류 응답이면 실패합니다(MediaWiki API는 오류도 HTTP 200으로 반환하므로).
        if (root.TryGetPropertyValue("error", out JsonNode? error))
            throw new InvalidOperationException($"Cargo API 오류: {error?.ToJsonString()}");

        // 행 배열이 없으면 실패합니다(빈 목록으로 오해하지 않도록).
        if (root["cargoquery"] is not JsonArray rows)
            throw new InvalidOperationException("Cargo 응답에 cargoquery 배열이 없습니다.");

        // 각 행의 title 객체에서 ID를 읽습니다.
        var ids = new List<string>();
        foreach (JsonNode? item in rows)
        {
            // 모양이 다르거나 값이 비어 있는 행은 건너뜁니다.
            if (item is not JsonObject row) continue;
            if (row["title"] is not JsonObject title) continue;
            if (title[resultKey] is not { } valueNode) continue;

            // 값이 빈 문자열이면 읽을 ID가 없으므로 건너뜁니다.
            string raw = valueNode.ToString().Trim();
            if (string.IsNullOrEmpty(raw)) continue;

            // 한 행에 여러 ID가 콤마로 들어 있을 수 있으므로 나눕니다.
            ids.AddRange(raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }

        return new CargoPage(rows.Count, ids);
    }
}

/// <summary>
/// 설정된 cargoquery URL을 해석하고 페이지별 URL을 만드는 쿼리입니다.
/// </summary>
internal sealed class CargoQuery
{
    // 페이지 URL을 만들 재료
    private readonly string baseUrl;
    private readonly NameValueCollection parameters;

    /// <summary>
    /// 응답 JSON의 title 객체에서 ID를 읽을 키를 가져옵니다.
    /// </summary>
    public string ResultKey { get; }

    /// <summary>
    /// 첫 페이지의 offset을 가져옵니다.
    /// </summary>
    public int StartOffset { get; }

    /// <summary>
    /// 해석을 마친 값으로 쿼리를 만듭니다. 외부에서는 <see cref="Parse"/>로만 만듭니다.
    /// </summary>
    /// <param name="baseUrl">쿼리 문자열을 뺀 API URL.</param>
    /// <param name="parameters">보정을 마친 쿼리 매개변수.</param>
    /// <param name="resultKey">응답에서 ID를 읽을 키.</param>
    /// <param name="startOffset">첫 페이지의 offset.</param>
    private CargoQuery(string baseUrl, NameValueCollection parameters, string resultKey, int startOffset)
    {
        this.baseUrl = baseUrl;
        this.parameters = parameters;
        ResultKey = resultKey;
        StartOffset = startOffset;
    }

    /// <summary>
    /// cargoquery URL을 해석하고, 페이징에 필요한 매개변수(order_by, format, limit)를 보정합니다.
    /// </summary>
    /// <param name="url">설정된 cargoquery URL.</param>
    /// <returns>해석한 쿼리.</returns>
    /// <exception cref="InvalidOperationException">절대 URL이 아니거나, action=cargoquery나 fields=가 없거나, 필드명을 추론할 수 없는 경우.</exception>
    public static CargoQuery Parse(string url)
    {
        // 절대 URL이 아니면 실패합니다.
        if (Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) is false)
            throw new InvalidOperationException("VideoSource:Url이 절대 URL이 아닙니다.");

        // cargoquery가 아니면 실패합니다.
        NameValueCollection parameters = HttpUtility.ParseQueryString(uri.Query);
        bool isCargoQuery = string.Equals(parameters["action"], "cargoquery", StringComparison.OrdinalIgnoreCase);
        if (isCargoQuery is false)
            throw new InvalidOperationException("VideoSource:Url에 action=cargoquery가 없습니다.");

        // 첫 필드가 없으면 ID를 읽을 키를 정할 수 없으므로 실패합니다.
        string firstField = (parameters["fields"] ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault()
            ?? throw new InvalidOperationException("VideoSource:Url에 fields=가 없습니다.");

        // 첫 필드에서 응답 키를 추론합니다.
        // fields 항목은 "Table.Field" 또는 "Table.Field=alias" 형식입니다. 응답 키는 alias가 있으면 alias, 없으면 필드명입니다.
        int aliasIndex = firstField.IndexOf('=');
        string expression = aliasIndex >= 0 ? firstField[..aliasIndex].Trim() : firstField;
        string? alias = aliasIndex >= 0 ? firstField[(aliasIndex + 1)..].Trim() : null;
        string resultKey = string.IsNullOrEmpty(alias) ? expression[(expression.LastIndexOf('.') + 1)..] : alias;
        if (string.IsNullOrEmpty(resultKey))
            throw new InvalidOperationException("VideoSource:Url의 fields=에서 필드명을 추론할 수 없습니다.");

        // 정렬이 없으면 첫 필드로 정렬합니다(offset 페이징에서 행이 누락·중복되지 않도록).
        if (string.IsNullOrWhiteSpace(parameters["order_by"]))
            parameters["order_by"] = expression;

        // 응답 형식과 페이지 크기를 보정합니다.
        parameters["format"] = "json";
        if (int.TryParse(parameters["limit"], out int limit) is false || limit <= 0)
            parameters["limit"] = CargoVideoIdSource.DefaultLimit.ToString();

        // 시작 offset을 읽고 쿼리를 만듭니다.
        int startOffset = int.TryParse(parameters["offset"], out int offset) && offset > 0 ? offset : 0;
        string baseUrl = uri.GetLeftPart(UriPartial.Path);
        return new CargoQuery(baseUrl, parameters, resultKey, startOffset);
    }

    /// <summary>
    /// 주어진 offset의 페이지를 요청할 URL을 만듭니다.
    /// </summary>
    /// <param name="offset">페이지의 시작 행.</param>
    /// <returns>페이지 URL.</returns>
    public string BuildPageUrl(int offset)
    {
        NameValueCollection pageParameters = HttpUtility.ParseQueryString(string.Empty);
        pageParameters.Add(parameters);
        pageParameters["offset"] = offset.ToString();
        return $"{baseUrl}?{pageParameters}";
    }
}
