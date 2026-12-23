using System.Linq.Expressions;

namespace YoutubeStatKeeper.Service.Endpoints;

/// <summary>
/// 영상 목록 조회의 sort 값을 정렬 조건으로 바꾸는 도우미입니다.
/// </summary>
internal static class VideoSort
{
    /// <summary>
    /// 요청에 sort가 없을 때 쓰는 정렬 기준입니다.
    /// </summary>
    public const string Default = "-viewCount";

    /// <summary>
    /// 쓸 수 있는 정렬 기준을 가져옵니다. <see cref="SortedBy"/>가 처리하는 기준과 같아야 합니다.
    /// </summary>
    public static IReadOnlyList<string> Keys { get; } = ["viewCount", "likeCount", "commentCount", "publishedAt", "statusSince"];

    /// <summary>
    /// 영상을 sort 값에 맞게 정렬합니다. 값이 없는 영상은 방향과 관계없이 맨 뒤에 둡니다.
    /// </summary>
    /// <param name="videos">정렬할 영상.</param>
    /// <param name="sort">정렬 기준. 앞에 -가 붙으면 내림차순입니다.</param>
    /// <returns>정렬한 영상. 모르는 정렬 기준이면 null.</returns>
    public static IQueryable<VideoRow>? SortedBy(this IQueryable<VideoRow> videos, string sort)
    {
        // 방향과 기준을 나눕니다.
        (string key, bool isDescending) = ListSort.Parse(sort);
        Expression<Func<VideoRow, string>> id = x => x.Video.VideoId;

        return key switch
        {
            "viewCount" => videos.Sort(x => x.Video.ViewCount == null, x => x.Video.ViewCount, id, isDescending),
            "likeCount" => videos.Sort(x => x.Video.LikeCount == null, x => x.Video.LikeCount, id, isDescending),
            "commentCount" => videos.Sort(x => x.Video.CommentCount == null, x => x.Video.CommentCount, id, isDescending),
            "publishedAt" => videos.Sort(
                x => x.Video.Metadata.PublishedAt == null, x => x.Video.Metadata.PublishedAt, id, isDescending),
            "statusSince" => videos.Sort(x => x.StatusSince == null, x => x.StatusSince, id, isDescending),
            _ => null,
        };
    }
}
