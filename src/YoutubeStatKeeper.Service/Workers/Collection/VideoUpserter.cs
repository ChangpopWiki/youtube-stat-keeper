using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.YouTube;

namespace YoutubeStatKeeper.Service.Workers.Collection;

public class VideoUpserter
{
    private readonly AppDbContext _db;
    private readonly Dictionary<string, Video> _videos = new();
    private readonly Dictionary<(string VideoId, DateOnly SnapshotDate), VideoStatsDaily> _stats = new();

    // PrefetchAsync 이후에는 딕셔너리에 없음 = DB에 없음으로 간주한다.
    private bool _prefetched;

    public VideoUpserter(AppDbContext db)
    {
        _db = db;
    }

    public async Task PrefetchAsync(IReadOnlyList<VideoDto> videos, DateOnly today, CancellationToken ct)
    {
        _prefetched = true;
        if (videos.Count == 0)
            return;

        var ids = videos.Select(v => v.VideoId).ToList();

        foreach (var video in await _db.Videos.Where(v => ids.Contains(v.VideoId)).ToListAsync(ct))
            _videos[video.VideoId] = video;

        foreach (var stats in await _db.VideoStatsDailies
                     .Where(s => s.SnapshotDate == today && ids.Contains(s.VideoId))
                     .ToListAsync(ct))
            _stats[(stats.VideoId, stats.SnapshotDate)] = stats;
    }

    public async Task<ProcessResult> ProcessAsync(VideoDto dto, DateOnly today, CancellationToken ct)
    {
        var existing = await FindVideoAsync(dto.VideoId, ct);
        var isNew = false;
        var metadataChanged = false;

        if (existing is null)
        {
            isNew = true;
            // New video: insert + initial metadata history snapshot
            var video = new Video
            {
                VideoId = dto.VideoId,
                Title = dto.Title,
                ChannelId = dto.ChannelId,
                ChannelTitle = dto.ChannelTitle,
                PublishedAt = dto.PublishedAt,
                Duration = dto.DurationSeconds,
                Tags = dto.Tags,
                Description = dto.Description,
                CategoryId = dto.CategoryId,
                ViewCount = dto.ViewCount,
                LikeCount = dto.LikeCount,
                CommentCount = dto.CommentCount,
                IsAvailable = true,
                IsTracked = true,
                UpdatedAt = DateTime.UtcNow
            };
            _db.Videos.Add(video);
            _videos[video.VideoId] = video;

            _db.VideoMetadataHistories.Add(new VideoMetadataHistory
            {
                VideoId = dto.VideoId,
                Title = dto.Title,
                ChannelId = dto.ChannelId,
                ChannelTitle = dto.ChannelTitle,
                PublishedAt = dto.PublishedAt,
                Duration = dto.DurationSeconds,
                Tags = dto.Tags,
                Description = dto.Description,
                CategoryId = dto.CategoryId,
                RecordedDate = today
            });

            _db.VideoStatusHistories.Add(new VideoStatusHistory
            {
                VideoId = dto.VideoId,
                Status = CollectionStatus.Available,
                RecordedDate = today
            });
        }
        else
        {
            var wasAvailable = existing.IsAvailable && existing.IsTracked;
            // Existing video: check for metadata changes
            if (HasMetadataChanged(existing, dto))
            {
                metadataChanged = true;
                _db.VideoMetadataHistories.Add(new VideoMetadataHistory
                {
                    VideoId = dto.VideoId,
                    Title = dto.Title,
                    ChannelId = dto.ChannelId,
                    ChannelTitle = dto.ChannelTitle,
                    PublishedAt = dto.PublishedAt,
                    Duration = dto.DurationSeconds,
                    Tags = dto.Tags,
                    Description = dto.Description,
                    CategoryId = dto.CategoryId,
                    RecordedDate = today
                });

                existing.Title = dto.Title;
                existing.ChannelId = dto.ChannelId;
                existing.ChannelTitle = dto.ChannelTitle;
                existing.PublishedAt = dto.PublishedAt;
                existing.Duration = dto.DurationSeconds;
                existing.Tags = dto.Tags;
                existing.Description = dto.Description;
                existing.CategoryId = dto.CategoryId;
            }

            // Update stats
            existing.ViewCount = dto.ViewCount;
            existing.LikeCount = dto.LikeCount;
            existing.CommentCount = dto.CommentCount;
            existing.IsAvailable = true;
            existing.IsTracked = true;
            existing.UpdatedAt = DateTime.UtcNow;

            if (!wasAvailable)
            {
                _db.VideoStatusHistories.Add(new VideoStatusHistory
                {
                    VideoId = dto.VideoId,
                    Status = CollectionStatus.Available,
                    RecordedDate = today
                });
            }
        }

        // Upsert daily stats
        var existingStats = await FindStatsAsync(dto.VideoId, today, ct);
        if (existingStats is null)
        {
            var stats = new VideoStatsDaily
            {
                VideoId = dto.VideoId,
                SnapshotDate = today,
                ViewCount = dto.ViewCount,
                LikeCount = dto.LikeCount,
                CommentCount = dto.CommentCount
            };
            _db.VideoStatsDailies.Add(stats);
            _stats[(stats.VideoId, stats.SnapshotDate)] = stats;
        }
        else
        {
            existingStats.ViewCount = dto.ViewCount;
            existingStats.LikeCount = dto.LikeCount;
            existingStats.CommentCount = dto.CommentCount;
        }

        return new ProcessResult(isNew, metadataChanged);
    }

    private async Task<Video?> FindVideoAsync(string videoId, CancellationToken ct)
    {
        if (_prefetched)
            return _videos.GetValueOrDefault(videoId);

        return await _db.Videos.FindAsync([videoId], ct);
    }

    private async Task<VideoStatsDaily?> FindStatsAsync(string videoId, DateOnly today, CancellationToken ct)
    {
        if (_prefetched)
            return _stats.GetValueOrDefault((videoId, today));

        return await _db.VideoStatsDailies.FindAsync([videoId, today], ct);
    }

    internal static bool HasMetadataChanged(Video existing, VideoDto dto)
    {
        return existing.Title != dto.Title
            || existing.ChannelId != dto.ChannelId
            || existing.ChannelTitle != dto.ChannelTitle
            || existing.PublishedAt != dto.PublishedAt
            || existing.Duration != dto.DurationSeconds
            || existing.Tags != dto.Tags
            || existing.Description != dto.Description
            || existing.CategoryId != dto.CategoryId;
    }
}
