using System.Text.RegularExpressions;

namespace YoutubeStatKeeper.Core.VideoSource;

public static partial class VideoIds
{
    [GeneratedRegex("^[A-Za-z0-9_-]{11}$")]
    private static partial Regex VideoIdPattern();

    public static bool IsValid(string id) => VideoIdPattern().IsMatch(id);

    // 앞뒤 공백을 제거하고, 형식이 맞는 ID만 처음 등장 순서대로 중복 없이 남긴다.
    public static (IReadOnlyList<string> Valid, IReadOnlyList<string> Invalid) Normalize(IEnumerable<string> rawIds)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var valid = new List<string>();
        var invalid = new List<string>();
        foreach (var raw in rawIds)
        {
            var id = raw.Trim();
            if (!IsValid(id))
                invalid.Add(id);
            else if (seen.Add(id))
                valid.Add(id);
        }
        return (valid, invalid);
    }
}
