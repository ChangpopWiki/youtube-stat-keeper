namespace YoutubeStatKeeper.Service.VideoSource;

/// <summary>
/// 추적할 영상 ID 목록을 어디서 가져올지 정하는 설정입니다.
/// </summary>
public class VideoSourceOptions
{
    /// <summary>
    /// 설정 파일에서 이 설정을 읽어 올 섹션 이름입니다.
    /// </summary>
    public const string SectionName = "VideoSource";

    /// <summary>
    /// 소스 종류를 가져오거나 설정합니다. 미설정을 감지하기 위해 nullable입니다.
    /// </summary>
    public VideoSourceType? Type { get; set; }

    /// <summary>
    /// 목록을 가져올 URL을 가져오거나 설정합니다.
    /// </summary>
    public string Url { get; set; } = string.Empty;
}

/// <summary>
/// 영상 ID 소스의 종류입니다.
/// </summary>
public enum VideoSourceType
{
    /// <summary>
    /// MediaWiki Cargo의 cargoquery API입니다.
    /// </summary>
    Cargo,

    /// <summary>
    /// 콤마나 줄바꿈으로 나뉜 평문 목록입니다.
    /// </summary>
    Text
}
