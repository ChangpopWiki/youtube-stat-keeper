using System.Collections.Specialized;
using System.Text.Json.Nodes;
using System.Web;
using Microsoft.Extensions.Options;

namespace YoutubeStatKeeper.Core.VideoSource;

// MediaWiki Cargo action=cargoquery 결과를 전부 페이징해 ID 목록을 만든다.
// 목록이 잘리면 빠진 영상이 모두 추적 제외로 기록되므로, 의심스러운 응답은 빈 결과가 아니라 예외로 처리한다.
public class CargoVideoIdSource : IVideoIdSource
{
    internal const int DefaultLimit = 500;

    // 무한 페이징 방지용 안전장치. 넘으면 목록을 자르지 않고 실패한다.
    internal const int MaxPages = 1000;

    private readonly HttpClient _httpClient;
    private readonly CargoQuery _query;

    public CargoVideoIdSource(HttpClient httpClient, IOptions<VideoSourceOptions> options)
    {
        _httpClient = httpClient;
        _query = CargoQuery.Parse(options.Value.Url);
    }

    // 설정 검증용. 문제가 없으면 null, 있으면 사유를 반환한다.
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

    public async Task<IReadOnlyList<string>> GetTrackedVideoIdsAsync(CancellationToken ct = default)
    {
        var ids = new List<string>();
        var offset = _query.StartOffset;

        for (var pages = 0; ; pages++)
        {
            if (pages >= MaxPages)
                throw new InvalidOperationException($"Cargo 페이징이 {MaxPages}페이지를 넘었습니다 (offset {offset}). 목록을 자르지 않고 중단합니다.");

            using var response = await _httpClient.GetAsync(_query.BuildPageUrl(offset), ct);
            response.EnsureSuccessStatusCode();

            var page = ParseCargoResponse(await response.Content.ReadAsStringAsync(ct), _query.ResultKey);
            if (page.RowCount == 0)
                break;

            ids.AddRange(page.Ids);

            // 서버가 요청한 limit보다 적게 줄 수 있으므로(최대 limit 상한 등) 실제 받은 행 수만큼 넘긴다.
            offset += page.RowCount;
        }

        return ids;
    }

    internal sealed record CargoPage(int RowCount, IReadOnlyList<string> Ids);

    internal static CargoPage ParseCargoResponse(string json, string resultKey)
    {
        if (JsonNode.Parse(json) is not JsonObject root)
            throw new InvalidOperationException("Cargo 응답이 JSON 객체가 아닙니다.");

        // MediaWiki API는 오류도 HTTP 200으로 반환한다.
        if (root.TryGetPropertyValue("error", out var error))
            throw new InvalidOperationException($"Cargo API 오류: {error?.ToJsonString()}");

        if (!root.TryGetPropertyValue("cargoquery", out var cq) || cq is not JsonArray rows)
            throw new InvalidOperationException("Cargo 응답에 cargoquery 배열이 없습니다.");

        var ids = new List<string>();
        foreach (var item in rows)
        {
            if (item is not JsonObject row) continue;
            if (!row.TryGetPropertyValue("title", out var titleNode) || titleNode is not JsonObject title) continue;
            if (!title.TryGetPropertyValue(resultKey, out var val) || val is null) continue;

            var raw = val.ToString().Trim();
            if (string.IsNullOrEmpty(raw)) continue;

            // 한 행에 여러 ID가 콤마로 들어 있을 수 있다.
            ids.AddRange(raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }

        return new CargoPage(rows.Count, ids);
    }
}

// 설정된 cargoquery URL을 해석하고 페이지별 URL을 만든다.
internal sealed class CargoQuery
{
    private readonly string _baseUrl;
    private readonly NameValueCollection _parameters;

    // 응답 JSON의 title 객체에서 ID를 읽을 키
    public string ResultKey { get; }
    public int StartOffset { get; }

    private CargoQuery(string baseUrl, NameValueCollection parameters, string resultKey, int startOffset)
    {
        _baseUrl = baseUrl;
        _parameters = parameters;
        ResultKey = resultKey;
        StartOffset = startOffset;
    }

    public static CargoQuery Parse(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            throw new InvalidOperationException("VideoSource:Url이 절대 URL이 아닙니다.");

        var parameters = HttpUtility.ParseQueryString(uri.Query);

        if (!string.Equals(parameters["action"], "cargoquery", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("VideoSource:Url에 action=cargoquery가 없습니다.");

        var firstField = (parameters["fields"] ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault()
            ?? throw new InvalidOperationException("VideoSource:Url에 fields=가 없습니다.");

        // fields 항목은 "Table.Field" 또는 "Table.Field=alias" 형식이다. 응답 키는 alias가 있으면 alias, 없으면 필드명.
        var aliasIndex = firstField.IndexOf('=');
        var expression = aliasIndex >= 0 ? firstField[..aliasIndex].Trim() : firstField;
        var alias = aliasIndex >= 0 ? firstField[(aliasIndex + 1)..].Trim() : null;
        var resultKey = !string.IsNullOrEmpty(alias) ? alias : expression[(expression.LastIndexOf('.') + 1)..];
        if (string.IsNullOrEmpty(resultKey))
            throw new InvalidOperationException("VideoSource:Url의 fields=에서 필드명을 추론할 수 없습니다.");

        // 정렬이 없으면 offset 페이징에서 행이 누락·중복될 수 있다.
        if (string.IsNullOrWhiteSpace(parameters["order_by"]))
            parameters["order_by"] = expression;

        parameters["format"] = "json";

        if (!int.TryParse(parameters["limit"], out var limit) || limit <= 0)
            parameters["limit"] = CargoVideoIdSource.DefaultLimit.ToString();

        var startOffset = int.TryParse(parameters["offset"], out var offset) && offset > 0 ? offset : 0;

        var baseUrl = uri.GetLeftPart(UriPartial.Path);
        return new CargoQuery(baseUrl, parameters, resultKey, startOffset);
    }

    public string BuildPageUrl(int offset)
    {
        var parameters = HttpUtility.ParseQueryString(string.Empty);
        parameters.Add(_parameters);
        parameters["offset"] = offset.ToString();
        return $"{_baseUrl}?{parameters}";
    }
}
