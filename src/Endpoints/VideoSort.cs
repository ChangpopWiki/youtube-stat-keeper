using System.Linq.Expressions;
using YoutubeStatKeeper.Service.Models;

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
    /// 영상을 sort 값에 맞게 정렬합니다. 값이 없는 영상은 방향과 관계없이 맨 뒤에 둡니다.
    /// </summary>
    /// <param name="videos">정렬할 영상.</param>
    /// <param name="sort">정렬 기준. 앞에 -가 붙으면 내림차순입니다.</param>
    /// <returns>정렬한 영상. 모르는 정렬 기준이면 null.</returns>
    public static IQueryable<Video>? SortedBy(this IQueryable<Video> videos, string sort)
    {
        // 방향과 기준을 나눕니다.
        bool isDescending = sort.StartsWith('-');
        string key = isDescending ? sort[1..] : sort;

        return key switch
        {
            "viewCount" => videos.Sort(v => v.ViewCount == null, v => v.ViewCount, isDescending),
            "likeCount" => videos.Sort(v => v.LikeCount == null, v => v.LikeCount, isDescending),
            "commentCount" => videos.Sort(v => v.CommentCount == null, v => v.CommentCount, isDescending),
            "publishedAt" => videos.Sort(v => v.Metadata.PublishedAt == null, v => v.Metadata.PublishedAt, isDescending),
            _ => null,
        };
    }

    /// <summary>
    /// 값이 있는 영상을 먼저 정렬하고, 값이 같으면 영상 ID순으로 놓습니다.
    /// 같은 값끼리의 순서가 요청마다 달라지면 페이지 사이에 영상이 겹치거나 빠지기 때문입니다.
    /// </summary>
    /// <typeparam name="TKey">정렬할 값의 타입.</typeparam>
    /// <param name="videos">정렬할 영상.</param>
    /// <param name="isMissing">정렬할 값이 없는지 확인하는 식.</param>
    /// <param name="key">정렬할 값을 고르는 식.</param>
    /// <param name="isDescending">True면 내림차순, false면 오름차순으로 정렬합니다.</param>
    /// <returns>정렬한 영상.</returns>
    private static IQueryable<Video> Sort<TKey>(
        this IQueryable<Video> videos,
        Expression<Func<Video, bool>> isMissing,
        Expression<Func<Video, TKey>> key,
        bool isDescending)
    {
        IOrderedQueryable<Video> presentFirst = videos.OrderBy(isMissing);
        IOrderedQueryable<Video> sorted = isDescending ? presentFirst.ThenByDescending(key) : presentFirst.ThenBy(key);
        return sorted.ThenBy(v => v.VideoId);
    }
}
