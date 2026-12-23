using System.Linq.Expressions;

namespace YoutubeStatKeeper.Service.Endpoints;

/// <summary>
/// 채널 목록 조회의 sort 값을 정렬 조건으로 바꾸는 도우미입니다.
/// </summary>
internal static class ChannelSort
{
    /// <summary>
    /// 요청에 sort가 없을 때 쓰는 정렬 기준입니다.
    /// </summary>
    public const string Default = "-viewCount";

    /// <summary>
    /// 쓸 수 있는 정렬 기준을 가져옵니다. <see cref="SortedBy"/>가 처리하는 기준과 같아야 합니다.
    /// </summary>
    public static IReadOnlyList<string> Keys { get; } = ["viewCount", "subscriberCount", "videoCount", "trackedVideoCount"];

    /// <summary>
    /// 채널을 sort 값에 맞게 정렬합니다. 값이 없는 채널은 방향과 관계없이 맨 뒤에 둡니다.
    /// </summary>
    /// <param name="channels">정렬할 채널.</param>
    /// <param name="sort">정렬 기준. 앞에 -가 붙으면 내림차순입니다.</param>
    /// <returns>정렬한 채널. 모르는 정렬 기준이면 null.</returns>
    public static IQueryable<ChannelRow>? SortedBy(this IQueryable<ChannelRow> channels, string sort)
    {
        // 방향과 기준을 나눕니다.
        (string key, bool isDescending) = ListSort.Parse(sort);
        Expression<Func<ChannelRow, string>> id = x => x.Channel.ChannelId;

        return key switch
        {
            "viewCount" => channels.Sort(x => x.Channel.ViewCount == null, x => x.Channel.ViewCount, id, isDescending),
            "subscriberCount" => channels.Sort(
                x => x.Channel.SubscriberCount == null, x => x.Channel.SubscriberCount, id, isDescending),
            "videoCount" => channels.Sort(x => x.Channel.VideoCount == null, x => x.Channel.VideoCount, id, isDescending),
            "trackedVideoCount" => channels.Sort(x => false, x => x.TrackedVideoCount, id, isDescending),
            _ => null,
        };
    }
}
