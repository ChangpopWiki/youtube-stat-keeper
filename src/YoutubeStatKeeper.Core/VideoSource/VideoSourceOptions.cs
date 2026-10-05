namespace YoutubeStatKeeper.Core.VideoSource;

public class VideoSourceOptions
{
    public const string SectionName = "VideoSource";

    // 미설정을 감지하기 위해 nullable
    public VideoSourceType? Type { get; set; }

    public string Url { get; set; } = string.Empty;
}

public enum VideoSourceType
{
    Cargo,
    Text
}
