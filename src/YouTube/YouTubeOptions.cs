namespace YoutubeStatKeeper.Service.YouTube;

/// <summary>
/// YouTube Data API 접속 설정입니다.
/// </summary>
public class YouTubeOptions
{
    /// <summary>
    /// 설정 파일에서 이 설정을 읽어 올 섹션 이름입니다.
    /// </summary>
    public const string SectionName = "YouTube";

    /// <summary>
    /// API 키를 가져오거나 설정합니다.
    /// </summary>
    public string ApiKey { get; set; } = string.Empty;
}
