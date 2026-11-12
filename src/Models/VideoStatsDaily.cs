namespace YoutubeStatKeeper.Service.Models;

/// <summary>
/// 영상 통계의 하루 스냅숏 행입니다.
/// </summary>
public class VideoStatsDaily : IDailyStats
{
    /// <summary>
    /// 대상 영상 ID를 가져오거나 설정합니다.
    /// </summary>
    public required string VideoId { get; set; }

    /// <summary>
    /// 스냅숏 날짜(KST)를 가져오거나 설정합니다.
    /// </summary>
    public required DateOnly SnapshotDate { get; set; }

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
    /// 이 행을 마지막으로 쓴 run의 ID를 가져오거나 설정합니다.
    /// </summary>
    public required int RunId { get; set; }

    /// <summary>
    /// 대상 영상을 가져오거나 설정합니다.
    /// </summary>
    public Video? Video { get; set; }

    /// <inheritdoc/>
    string IDailyStats.TrackedId => VideoId;
}
