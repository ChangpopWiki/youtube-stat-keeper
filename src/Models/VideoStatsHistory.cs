namespace YoutubeStatKeeper.Service.Models;

/// <summary>
/// 성공한 run마다 영상 하나에 한 행씩 남기는 통계 이력 행입니다. 한 번 쓴 행은 바꾸지 않습니다.
/// </summary>
public class VideoStatsHistory
{
    /// <summary>
    /// 대상 영상 ID를 가져오거나 설정합니다.
    /// </summary>
    public required string VideoId { get; set; }

    /// <summary>
    /// 이 통계를 수집한 run의 ID를 가져오거나 설정합니다.
    /// </summary>
    public required int RunId { get; set; }

    /// <summary>
    /// 조회수를 가져오거나 설정합니다.
    /// </summary>
    public long? ViewCount { get; set; }

    /// <summary>
    /// 좋아요 수를 가져오거나 설정합니다.
    /// </summary>
    public long? LikeCount { get; set; }

    /// <summary>
    /// 댓글 수를 가져오거나 설정합니다.
    /// </summary>
    public long? CommentCount { get; set; }

    /// <summary>
    /// 대상 영상을 가져오거나 설정합니다.
    /// </summary>
    public Video? Video { get; set; }
}
