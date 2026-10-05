using System.Xml;
using Google.Apis.Services;
using Google.Apis.YouTube.v3;
using Google.Apis.YouTube.v3.Data;
using Microsoft.Extensions.Configuration;

namespace YoutubeStatKeeper.Core.YouTube;

public class YouTubeClient : IYouTubeClient, IDisposable
{
    private readonly YouTubeService _service;

    public YouTubeClient(IConfiguration configuration)
    {
        var apiKey = configuration["YouTube:ApiKey"]
            ?? throw new InvalidOperationException("YouTube:ApiKey가 설정되지 않았습니다.");

        _service = new YouTubeService(new BaseClientService.Initializer
        {
            ApiKey = apiKey,
            ApplicationName = "YoutubeStatKeeper"
        });
    }

    public async Task<IReadOnlyList<VideoDto>> GetVideosAsync(IReadOnlyList<string> ids, CancellationToken ct = default)
    {
        var request = _service.Videos.List("snippet,contentDetails,statistics");
        request.Id = string.Join(",", ids);

        var response = await request.ExecuteAsync(ct);

        if (response.Items is null)
            return [];

        return response.Items.Select(v => new VideoDto(
            VideoId: v.Id,
            Title: v.Snippet?.Title ?? string.Empty,
            ChannelId: v.Snippet?.ChannelId ?? string.Empty,
            ChannelTitle: v.Snippet?.ChannelTitle ?? string.Empty,
            PublishedAt: SafeGetPublishedAt(v.Snippet),
            DurationSeconds: ParseDuration(v.ContentDetails?.Duration),
            Tags: v.Snippet?.Tags is not null ? string.Join(",", v.Snippet.Tags) : null,
            Description: v.Snippet?.Description,
            CategoryId: v.Snippet?.CategoryId,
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
            Title: c.Snippet?.Title ?? string.Empty,
            Description: c.Snippet?.Description,
            CustomUrl: c.Snippet?.CustomUrl,
            PublishedAt: SafeGetPublishedAt(c.Snippet),
            SubscriberCount: (long?)c.Statistics?.SubscriberCount,
            ViewCount: (long?)c.Statistics?.ViewCount,
            VideoCount: (long?)c.Statistics?.VideoCount
        )).ToList();
    }

    private static DateTime? SafeGetPublishedAt(VideoSnippet? snippet)
    {
        if (snippet is null) return null;
        try { return snippet.PublishedAtDateTimeOffset?.UtcDateTime; }
        catch (FormatException) { return null; }
        catch { return null; }
    }

    private static DateTime? SafeGetPublishedAt(ChannelSnippet? snippet)
    {
        if (snippet is null) return null;
        try { return snippet.PublishedAtDateTimeOffset?.UtcDateTime; }
        catch (FormatException) { return null; }
        catch { return null; }
    }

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
