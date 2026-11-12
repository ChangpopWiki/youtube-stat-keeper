namespace YoutubeStatKeeper.Service.Models;

/// <summary>
/// 채널 메타데이터가 바뀔 때마다 남기는 이력 행입니다.
/// </summary>
public class ChannelMetadataHistory
{
    /// <summary>
    /// 이력 행의 ID를 가져오거나 설정합니다.
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// 대상 채널 ID를 가져오거나 설정합니다.
    /// </summary>
    public required string ChannelId { get; set; }

    /// <summary>
    /// 기록 시점의 채널 메타데이터를 가져오거나 설정합니다.
    /// </summary>
    public required ChannelMetadata Metadata { get; set; }

    /// <summary>
    /// 기록한 날짜(KST)를 가져오거나 설정합니다.
    /// </summary>
    public required DateOnly RecordedDate { get; set; }

    /// <summary>
    /// 이 이력을 남긴 run의 ID를 가져오거나 설정합니다.
    /// </summary>
    public required int RunId { get; set; }

    /// <summary>
    /// 대상 채널을 가져오거나 설정합니다.
    /// </summary>
    public Channel? Channel { get; set; }
}
