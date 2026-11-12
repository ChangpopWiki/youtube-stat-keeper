namespace YoutubeStatKeeper.Service.YouTube;

/// <summary>
/// YouTube API가 반환한 리소스(영상·채널) 데이터가 공통으로 갖는 모양입니다.
/// </summary>
/// <typeparam name="TMetadata">리소스의 메타데이터.</typeparam>
public interface IYouTubeResource<TMetadata>
{
    /// <summary>
    /// 리소스의 YouTube ID를 가져옵니다.
    /// </summary>
    string Id { get; }

    /// <summary>
    /// 리소스의 메타데이터를 가져옵니다.
    /// </summary>
    TMetadata Metadata { get; }
}
