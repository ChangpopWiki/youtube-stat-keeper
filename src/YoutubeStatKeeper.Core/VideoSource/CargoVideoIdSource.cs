using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;

namespace YoutubeStatKeeper.Core.VideoSource;

public class CargoVideoIdSource : IVideoIdSource
{
    private readonly HttpClient _httpClient;
    private readonly string _url;
    private readonly string _field;

    public CargoVideoIdSource(HttpClient httpClient, IConfiguration configuration)
    {
        _httpClient = httpClient;
        _url = configuration["VideoSource:Url"]
            ?? throw new InvalidOperationException("VideoSource:Url이 설정되지 않았습니다.");
        _field = ExtractField(_url)
            ?? throw new InvalidOperationException("VideoSource:Url에서 필드를 추론할 수 없습니다 (fields=...). fields=Table.Field 형식이 포함되어 있는지 확인하세요.");

    }

    public async Task<IReadOnlyList<string>> GetTrackedVideoIdsAsync(CancellationToken ct = default)
    {
        var allIds = new List<string>();
        var limit = ExtractLimit(_url) ?? 500;
        var offset = ExtractOffset(_url) ?? 0;

        while (true)
        {
            var pagedUrl = BuildCargoUrl(_url, limit, offset);
            var response = await _httpClient.GetAsync(pagedUrl, ct);
            response.EnsureSuccessStatusCode();

            var content = await response.Content.ReadAsStringAsync(ct);
            var ids = ParseCargoResponse(content, _field);

            if (ids.Count == 0)
                break;

            allIds.AddRange(ids);

            if (ids.Count < limit)
                break;

            offset += limit;

            if (offset > 100_000)
                break;
        }

        return allIds.Distinct().ToList();
    }

    internal static IReadOnlyList<string> ParseCargoResponse(string json, string field)
    {
        var root = JsonNode.Parse(json) as JsonObject;
        if (root is null) return [];
        if (!root.TryGetPropertyValue("cargoquery", out var cq) || cq is not JsonArray array)
            return [];

        var ids = new List<string>();
        foreach (var item in array)
        {
            if (item is not JsonObject row) continue;
            if (!row.TryGetPropertyValue("title", out var titleNode) || titleNode is not JsonObject title) continue;
            if (!title.TryGetPropertyValue(field, out var val) || val is null) continue;

            var raw = val.ToString().Trim();
            if (string.IsNullOrEmpty(raw)) continue;

            if (raw.Contains(','))
                ids.AddRange(raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            else
                ids.Add(raw);
        }

        return ids;
    }

    internal static string? ExtractField(string url)
    {
        var idx = url.IndexOf("fields=", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;
        var start = idx + 7;
        var end = url.IndexOfAny(['&', '#'], start);
        if (end < 0) end = url.Length;
        var raw = Uri.UnescapeDataString(url[start..end]);
        var first = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        if (string.IsNullOrWhiteSpace(first)) return null;
        var dot = first.LastIndexOf('.');
        return dot >= 0 ? first[(dot + 1)..] : first;
    }

    internal static int? ExtractLimit(string url)
    {
        var idx = url.IndexOf("limit=", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;
        var start = idx + 6;
        var end = start;
        while (end < url.Length && char.IsDigit(url[end])) end++;
        return int.TryParse(url.AsSpan(start, end - start), out var v) ? v : null;
    }

    internal static int? ExtractOffset(string url)
    {
        var idx = url.IndexOf("offset=", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;
        var start = idx + 7;
        var end = start;
        while (end < url.Length && char.IsDigit(url[end])) end++;
        return int.TryParse(url.AsSpan(start, end - start), out var v) ? v : null;
    }

    internal static string BuildCargoUrl(string url, int limit, int offset)
    {
        var hasQuery = url.Contains('?');
        var separator = hasQuery ? "&" : "?";

        if (url.Contains("limit=", StringComparison.OrdinalIgnoreCase))
            url = Regex.Replace(url, @"limit=\d+", $"limit={limit}", RegexOptions.IgnoreCase);
        else
        {
            url += $"{separator}limit={limit}";
            separator = "&";
        }

        if (url.Contains("offset=", StringComparison.OrdinalIgnoreCase))
            url = Regex.Replace(url, @"offset=\d+", $"offset={offset}", RegexOptions.IgnoreCase);
        else
            url += $"{separator}offset={offset}";

        return url;
    }
}
