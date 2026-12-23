using YoutubeStatKeeper.Service.Data;
using YoutubeStatKeeper.Service.Models;

namespace YoutubeStatKeeper.Service.Endpoints;

/// <summary>
/// 채널과, 영상에서 구한 값을 함께 읽는 조회 결과입니다.
/// </summary>
internal sealed class ChannelRow
{
    /// <summary>
    /// 채널을 가져오거나 설정합니다.
    /// </summary>
    public required Channel Channel { get; init; }

    /// <summary>
    /// 이 채널이 올린 영상 가운데 소스에 있는 영상 수를 가져오거나 설정합니다.
    /// </summary>
    public required int TrackedVideoCount { get; init; }
}

/// <summary>
/// 채널 조회에 영상에서 구한 값을 붙이는 도우미입니다.
/// </summary>
internal static class ChannelRowQueries
{
    /// <summary>
    /// 채널마다 소스에 있는 영상 수를 붙입니다.
    /// </summary>
    /// <param name="channels">조회할 채널.</param>
    /// <param name="dbContext">영상을 읽을 DB 컨텍스트.</param>
    /// <returns>영상 수를 붙인 채널.</returns>
    public static IQueryable<ChannelRow> WithTrackedVideoCount(this IQueryable<Channel> channels, AppDbContext dbContext) =>
        channels.Select(c => new ChannelRow
        {
            Channel = c,
            TrackedVideoCount = dbContext.Videos
                .Count(v => v.Metadata.ChannelId == c.ChannelId && v.Status != TrackingStatus.Untracked),
        });
}
