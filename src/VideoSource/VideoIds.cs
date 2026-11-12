using System.Text.RegularExpressions;

namespace YoutubeStatKeeper.Service.VideoSource;

/// <summary>
/// YouTube 영상 ID의 형식 검사와 정규화를 모은 도우미입니다.
/// </summary>
public static partial class VideoIds
{
    /// <summary>
    /// 영상 ID 형식(영숫자·밑줄·하이픈 11자)과 맞는지 검사하는 정규식을 가져옵니다.
    /// </summary>
    /// <returns>컴파일 타임에 생성한 정규식.</returns>
    [GeneratedRegex("^[A-Za-z0-9_-]{11}$")]
    private static partial Regex VideoIdPattern();

    /// <summary>
    /// 문자열이 영상 ID 형식과 맞는지 확인합니다.
    /// </summary>
    /// <param name="id">검사할 문자열.</param>
    /// <returns>형식이 맞으면 true, 아니면 false.</returns>
    public static bool IsValid(string id) => VideoIdPattern().IsMatch(id);

    /// <summary>
    /// 앞뒤 공백을 지운 ID를 형식이 맞는 것과 맞지 않는 것으로 나눕니다.
    /// 맞는 ID는 처음 등장 순서대로 중복 없이 남깁니다.
    /// </summary>
    /// <param name="rawIds">소스가 준 그대로의 ID.</param>
    /// <returns>형식이 맞는 ID와 맞지 않는 ID.</returns>
    public static (IReadOnlyList<string> Valid, IReadOnlyList<string> Invalid) Normalize(IEnumerable<string> rawIds)
    {
        // 형식과 중복을 확인하며 두 목록으로 나눕니다.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var valid = new List<string>();
        var invalid = new List<string>();
        foreach (string raw in rawIds)
        {
            string id = raw.Trim();

            // 형식이 맞지 않는 ID는 따로 모읍니다(호출자가 경고로 남기도록).
            if (IsValid(id) is false)
            {
                invalid.Add(id);
                continue;
            }

            // 처음 본 ID만 남깁니다.
            if (seen.Add(id))
                valid.Add(id);
        }

        return (valid, invalid);
    }
}
