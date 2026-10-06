using System.Xml;
using Google.Apis.Services;
using Google.Apis.YouTube.v3;
using Google.Apis.YouTube.v3.Data;
using Microsoft.Extensions.Options;
using YoutubeStatKeeper.Core.Models;

namespace YoutubeStatKeeper.Core.YouTube;

public class YouTubeClient : IYouTubeClient, IDisposable
{
    private readonly YouTubeService _service;

    public YouTubeClient(IOptions<YouTubeOptions> options)
    {
        var apiKey = options.Value.ApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("YouTube:ApiKey가 설정되지 않았습니다.");

        _service = new YouTubeService(new BaseClientService.Initializer
        {
            ApiKey = apiKey,
            ApplicationName = "YoutubeStatKeeper"
        });
    }

    public async Task<IReadOnlyList<VideoDto>> GetVideosAsync(IReadOnlyList<string> ids, CancellationToken ct = default)
    {
        var request = _service.Videos.List("snippet,contentDetails,statistics,status,liveStreamingDetails");
        request.Id = string.Join(",", ids);

        var response = await request.ExecuteAsync(ct);

        if (response.Items is null)
            return [];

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

    public async Task<IReadOnlyList<ChannelDto>> GetChannelsAsync(IReadOnlyList<string> ids, CancellationToken ct = default)
    {
        var request = _service.Channels.List("snippet,statistics");
        request.Id = string.Join(",", ids);

        var response = await request.ExecuteAsync(ct);

        if (response.Items is null)
            return [];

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

    private static DateTime? SafeGetPublishedAt(VideoSnippet? snippet) =>
        SafeGetUtc(() => snippet?.PublishedAtDateTimeOffset);

    private static DateTime? SafeGetPublishedAt(ChannelSnippet? snippet) =>
        SafeGetUtc(() => snippet?.PublishedAtDateTimeOffset);

    // 라이브러리의 *DateTimeOffset 접근자는 원본 문자열 형식이 어긋나면 예외를 던진다.
    private static DateTime? SafeGetUtc(Func<DateTimeOffset?> getter)
    {
        try { return getter()?.UtcDateTime; }
        catch { return null; }
    }

    // 응답 내 국가 코드 순서가 바뀌어도 메타데이터 변경으로 잡히지 않도록 정렬한다.
    internal static string? JoinRegions(IList<string>? regions) =>
        regions is null ? null : string.Join(",", regions.Order(StringComparer.Ordinal));

    internal static int ParseDuration(string? iso8601Duration)
    {
        if (string.IsNullOrEmpty(iso8601Duration))
            return 0;

        try
        {
            var timeSpan = XmlConvert.ToTimeSpan(iso8601Duration);
            return (int)timeSpan.TotalSeconds;
        }
        catch
        {
            return 0;
        }
    }

    public void Dispose()
    {
        _service.Dispose();
    }
}
