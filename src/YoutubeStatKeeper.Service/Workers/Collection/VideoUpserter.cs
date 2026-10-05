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

    public async Task<ProcessResult> ProcessAsync(VideoDto dto, DateOnly today, int runId, CancellationToken ct)
    {
        var existing = await FindVideoAsync(dto.VideoId, ct);
        var isNew = false;
        var metadataChanged = false;

        if (existing is null)
        {
            isNew = true;
            var video = new Video { VideoId = dto.VideoId };
            ApplyMetadata(video, dto);
            ApplyStats(video, dto);
            video.Status = CollectionStatus.Available;
            video.UpdatedAt = DateTime.UtcNow;
            _db.Videos.Add(video);
            _videos[video.VideoId] = video;

            _db.VideoMetadataHistories.Add(CreateMetadataSnapshot(dto, today, runId));
            _db.VideoStatusHistories.Add(new VideoStatusHistory
            {
                VideoId = dto.VideoId,
                Status = CollectionStatus.Available,
                RecordedDate = today,
                RunId = runId
            });
        }
        else
        {
            if (HasMetadataChanged(existing, dto))
            {
                metadataChanged = true;
                _db.VideoMetadataHistories.Add(CreateMetadataSnapshot(dto, today, runId));
                ApplyMetadata(existing, dto);
            }

            ApplyStats(existing, dto);
            existing.UpdatedAt = DateTime.UtcNow;

            if (existing.Status != CollectionStatus.Available)
            {
                existing.Status = CollectionStatus.Available;
                _db.VideoStatusHistories.Add(new VideoStatusHistory
                {
                    VideoId = dto.VideoId,
                    Status = CollectionStatus.Available,
                    RecordedDate = today,
                    RunId = runId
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
                CommentCount = dto.CommentCount,
                RunId = runId
            };
            _db.VideoStatsDailies.Add(stats);
            _stats[(stats.VideoId, stats.SnapshotDate)] = stats;
        }
        else
        {
            existingStats.ViewCount = dto.ViewCount;
            existingStats.LikeCount = dto.LikeCount;
            existingStats.CommentCount = dto.CommentCount;
            existingStats.RunId = runId;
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

    private static void ApplyMetadata(Video video, VideoDto dto)
    {
        video.Title = dto.Title;
        video.ChannelId = dto.ChannelId;
        video.ChannelTitle = dto.ChannelTitle;
        video.PublishedAt = dto.PublishedAt;
        video.Duration = dto.DurationSeconds;
        video.Tags = dto.Tags;
        video.Description = dto.Description;
        video.CategoryId = dto.CategoryId;
        video.PrivacyStatus = dto.PrivacyStatus;
        video.Embeddable = dto.Embeddable;
        video.MadeForKids = dto.MadeForKids;
        video.RegionAllowed = dto.RegionAllowed;
        video.RegionBlocked = dto.RegionBlocked;
        video.IsAgeRestricted = dto.IsAgeRestricted;
        video.ScheduledStartAt = dto.ScheduledStartAt;
        video.ActualStartAt = dto.ActualStartAt;
        video.ActualEndAt = dto.ActualEndAt;
    }

    private static void ApplyStats(Video video, VideoDto dto)
    {
        video.ViewCount = dto.ViewCount;
        video.LikeCount = dto.LikeCount;
        video.CommentCount = dto.CommentCount;
    }

    private static VideoMetadataHistory CreateMetadataSnapshot(VideoDto dto, DateOnly today, int runId) => new()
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
        PrivacyStatus = dto.PrivacyStatus,
        Embeddable = dto.Embeddable,
        MadeForKids = dto.MadeForKids,
        RegionAllowed = dto.RegionAllowed,
        RegionBlocked = dto.RegionBlocked,
        IsAgeRestricted = dto.IsAgeRestricted,
        ScheduledStartAt = dto.ScheduledStartAt,
        ActualStartAt = dto.ActualStartAt,
        ActualEndAt = dto.ActualEndAt,
        RecordedDate = today,
        RunId = runId
    };

    internal static bool HasMetadataChanged(Video existing, VideoDto dto)
    {
        return existing.Title != dto.Title
            || existing.ChannelId != dto.ChannelId
            || existing.ChannelTitle != dto.ChannelTitle
            || existing.PublishedAt != dto.PublishedAt
            || existing.Duration != dto.DurationSeconds
            || existing.Tags != dto.Tags
            || existing.Description != dto.Description
            || existing.CategoryId != dto.CategoryId
            || existing.PrivacyStatus != dto.PrivacyStatus
            || existing.Embeddable != dto.Embeddable
            || existing.MadeForKids != dto.MadeForKids
            || existing.RegionAllowed != dto.RegionAllowed
            || existing.RegionBlocked != dto.RegionBlocked
            || existing.IsAgeRestricted != dto.IsAgeRestricted
            || existing.ScheduledStartAt != dto.ScheduledStartAt
            || existing.ActualStartAt != dto.ActualStartAt
            || existing.ActualEndAt != dto.ActualEndAt;
    }
}
