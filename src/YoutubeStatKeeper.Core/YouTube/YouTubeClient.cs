using System.Xml;
using Google.Apis.Services;
using Google.Apis.YouTube.v3;
using Google.Apis.YouTube.v3.Data;
using Microsoft.Extensions.Options;
using YoutubeStatKeeper.Core.Models;

namespace YoutubeStatKeeper.Core.YouTube;

/// <summary>
/// Google API 클라이언트 라이브러리로 YouTube Data API를 호출하는 클라이언트입니다.
/// </summary>
public class YouTubeClient : IYouTubeClient, IDisposable
{
    // API 호출에 쓰는 라이브러리 서비스
    private readonly YouTubeService service;

    /// <summary>
    /// API 키를 확인하고, 그 키로 라이브러리 서비스를 만듭니다.
    /// </summary>
    /// <param name="options">API 키를 담은 설정.</param>
    /// <exception cref="InvalidOperationException">API 키가 설정되지 않은 경우.</exception>
    public YouTubeClient(IOptions<YouTubeOptions> options)
    {
        // 키가 없으면 호출할 수 없으므로 실패합니다.
        string apiKey = options.Value.ApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("YouTube:ApiKey가 설정되지 않았습니다.");

        // 키로 서비스를 만듭니다.
        service = new YouTubeService(new BaseClientService.Initializer
        {
            ApiKey = apiKey,
            ApplicationName = "YoutubeStatKeeper"
        });
    }

    /// <summary>
    /// videos.list를 호출해 메타데이터와 통계를 함께 조회합니다.
    /// </summary>
    /// <param name="ids">조회할 영상 ID(요청당 최대 50개).</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>API가 반환한 영상.</returns>
    public async Task<IReadOnlyList<VideoDto>> GetVideosAsync(IReadOnlyList<string> ids, CancellationToken cancellationToken = default)
    {
        // 필요한 파트를 모두 담아 한 번에 요청합니다.
        VideosResource.ListRequest request = service.Videos.List("snippet,contentDetails,statistics,status,liveStreamingDetails");
        request.Id = string.Join(",", ids);
        VideoListResponse response = await request.ExecuteAsync(cancellationToken);

        // 항목이 없으면 빈 목록을 돌려줍니다.
        if (response.Items is null)
            return [];

        // 응답 항목을 영상 데이터로 옮깁니다.
        return response.Items.Select(v => new VideoDto(
            VideoId: v.Id,
            Metadata: new VideoMetadata(
                Title: v.Snippet?.Title ?? string.Empty,
                ChannelId: v.Snippet?.ChannelId ?? string.Empty,
                ChannelTitle: v.Snippet?.ChannelTitle ?? string.Empty,
                PublishedAt: SafeGetPublishedAt(v.Snippet),
                DurationSeconds: ParseDuration(v.ContentDetails?.Duration),
                Tags: v.Snippet?.Tags is not null ? string.Join(",", v.Snippet.Tags) : null,
                Description: v.Snippet?.Description,
                CategoryId: v.Snippet?.CategoryId,
                PrivacyStatus: v.Status?.PrivacyStatus,
                Embeddable: v.Status?.Embeddable,
                MadeForKids: v.Status?.MadeForKids,
                RegionAllowed: JoinRegions(v.ContentDetails?.RegionRestriction?.Allowed),
                RegionBlocked: JoinRegions(v.ContentDetails?.RegionRestriction?.Blocked),
                IsAgeRestricted: v.ContentDetails is null ? null : v.ContentDetails.ContentRating?.YtRating == "ytAgeRestricted",
                ScheduledStartAt: SafeGetUtc(() => v.LiveStreamingDetails?.ScheduledStartTimeDateTimeOffset),
                ActualStartAt: SafeGetUtc(() => v.LiveStreamingDetails?.ActualStartTimeDateTimeOffset),
                ActualEndAt: SafeGetUtc(() => v.LiveStreamingDetails?.ActualEndTimeDateTimeOffset)),
            ViewCount: (long?)v.Statistics?.ViewCount,
            LikeCount: (long?)v.Statistics?.LikeCount,
            CommentCount: (long?)v.Statistics?.CommentCount
        )).ToList();
    }

    /// <summary>
    /// channels.list를 호출해 메타데이터와 통계를 함께 조회합니다.
    /// </summary>
    /// <param name="ids">조회할 채널 ID(요청당 최대 50개).</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>API가 반환한 채널.</returns>
    public async Task<IReadOnlyList<ChannelDto>> GetChannelsAsync(IReadOnlyList<string> ids, CancellationToken cancellationToken = default)
    {
        // 필요한 파트를 담아 한 번에 요청합니다.
        ChannelsResource.ListRequest request = service.Channels.List("snippet,statistics");
        request.Id = string.Join(",", ids);
        ChannelListResponse response = await request.ExecuteAsync(cancellationToken);

        // 항목이 없으면 빈 목록을 돌려줍니다.
        if (response.Items is null)
            return [];

        // 응답 항목을 채널 데이터로 옮깁니다.
        return response.Items.Select(c => new ChannelDto(
            ChannelId: c.Id,
            Metadata: new ChannelMetadata(
                Title: c.Snippet?.Title ?? string.Empty,
                Description: c.Snippet?.Description,
                CustomUrl: c.Snippet?.CustomUrl,
                PublishedAt: SafeGetPublishedAt(c.Snippet)),
            SubscriberCount: (long?)c.Statistics?.SubscriberCount,
            ViewCount: (long?)c.Statistics?.ViewCount,
            VideoCount: (long?)c.Statistics?.VideoCount,
            HiddenSubscriberCount: c.Statistics?.HiddenSubscriberCount
        )).ToList();
    }

    /// <summary>
    /// 영상의 게시 시각을 UTC로 읽습니다. 형식이 어긋나면 null을 돌려줍니다.
    /// </summary>
    /// <param name="snippet">영상 snippet 파트.</param>
    /// <returns>게시한 UTC 시각.</returns>
    private static DateTime? SafeGetPublishedAt(VideoSnippet? snippet) =>
        SafeGetUtc(() => snippet?.PublishedAtDateTimeOffset);

    /// <summary>
    /// 채널을 만든 시각을 UTC로 읽습니다. 형식이 어긋나면 null을 돌려줍니다.
    /// </summary>
    /// <param name="snippet">채널 snippet 파트.</param>
    /// <returns>채널을 만든 UTC 시각.</returns>
    private static DateTime? SafeGetPublishedAt(ChannelSnippet? snippet) =>
        SafeGetUtc(() => snippet?.PublishedAtDateTimeOffset);

    /// <summary>
    /// 라이브러리의 *DateTimeOffset 접근자로 시각을 읽어 UTC로 바꿉니다.
    /// 이 접근자는 원본 문자열 형식이 어긋나면 예외를 던지므로, 그때는 null을 돌려줍니다.
    /// </summary>
    /// <param name="getter">시각을 읽는 접근자 호출.</param>
    /// <returns>UTC 시각.</returns>
    private static DateTime? SafeGetUtc(Func<DateTimeOffset?> getter)
    {
        try { return getter()?.UtcDateTime; }
        catch { return null; }
    }

    /// <summary>
    /// 국가 코드 목록을 정렬해 콤마로 잇습니다.
    /// 응답 내 국가 코드 순서가 바뀌어도 메타데이터 변경으로 잡히지 않도록 정렬합니다.
    /// </summary>
    /// <param name="regions">API가 준 국가 코드.</param>
    /// <returns>정렬해 이은 문자열. 목록이 없으면 null.</returns>
    internal static string? JoinRegions(IList<string>? regions) =>
        regions is null ? null : string.Join(",", regions.Order(StringComparer.Ordinal));

    /// <summary>
    /// ISO 8601 기간 문자열(PT1H2M3S 등)을 초로 바꿉니다.
    /// </summary>
    /// <param name="iso8601Duration">API가 준 영상 길이.</param>
    /// <returns>영상 길이(초). 값이 없거나 해석할 수 없으면 0.</returns>
    internal static int ParseDuration(string? iso8601Duration)
    {
        // 값이 없으면 길이를 알 수 없으므로 0을 돌려줍니다.
        if (string.IsNullOrEmpty(iso8601Duration))
            return 0;

        // 해석하고, 형식이 어긋나면 0을 돌려줍니다.
        try
        {
            TimeSpan timeSpan = XmlConvert.ToTimeSpan(iso8601Duration);
            return (int)timeSpan.TotalSeconds;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// DI 컨테이너가 클라이언트를 폐기할 때 호출하며, 여기서는 라이브러리 서비스가 잡은 HTTP 자원을 놓습니다.
    /// </summary>
    public void Dispose()
    {
        service.Dispose();
    }
}
