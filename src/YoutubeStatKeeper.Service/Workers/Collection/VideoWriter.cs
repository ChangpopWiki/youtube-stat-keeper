using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.YouTube;

namespace YoutubeStatKeeper.Service.Workers.Collection;

// 영상 쪽 DB 쓰기를 모두 맡는다. 상태가 바뀔 때마다 상태 이력을, 메타데이터가 바뀔 때마다 메타데이터 이력을 남긴다.
public class VideoWriter(AppDbContext db, TimeProvider time)
{
    public async Task<UpsertResult> UpsertAsync(IReadOnlyList<VideoDto> dtos, CollectionRun run, CancellationToken ct)
    {
        var (videos, todayStats) = await LoadExistingAsync(dtos, run.SnapshotDate, ct);
        var newCount = 0;
        var metadataChangeCount = 0;

        foreach (var dto in dtos)
        {
            if (videos.TryGetValue(dto.VideoId, out var video))
            {
                if (Update(video, dto, run))
                    metadataChangeCount++;
            }
            else
            {
                videos[dto.VideoId] = Add(dto, run);
                newCount++;
            }

            UpsertStats(todayStats, dto, run);
        }

        return new UpsertResult(newCount, metadataChangeCount);
    }

    public async Task<int> TransitionAsync(
        IReadOnlyCollection<string> videoIds, CollectionStatus status, CollectionRun run, CancellationToken ct)
    {
        var transitions = 0;
        foreach (var chunk in videoIds.Chunk(DbBatch.Size))
        {
            var videos = await db.Videos
                .Where(v => chunk.Contains(v.VideoId) && v.Status != status)
                .ToListAsync(ct);
            foreach (var video in videos)
            {
                if (SetStatus(video, status, run))
                    transitions++;
            }
        }

        return transitions;
    }

    public async Task<int> UntrackAllExceptAsync(IReadOnlySet<string> trackedIds, CollectionRun run, CancellationToken ct)
    {
        var candidateIds = await db.Videos
            .Where(v => v.Status != CollectionStatus.Untracked)
            .Select(v => v.VideoId)
            .ToListAsync(ct);

        return await TransitionAsync(
            candidateIds.Where(id => !trackedIds.Contains(id)).ToList(), CollectionStatus.Untracked, run, ct);
    }

    // 같은 날 다시 수집했을 때, 이번 run이 쓰지 않은 오늘자 행(소스에서 빠졌거나 조회 실패한 항목)을 지운다.
    public Task<int> RemoveStaleStatsAsync(CollectionRun run, CancellationToken ct) =>
        db.VideoStatsDailies
            .Where(s => s.SnapshotDate == run.SnapshotDate && s.RunId != run.Id)
            .ExecuteDeleteAsync(ct);

    private async Task<(Dictionary<string, Video> Videos, Dictionary<string, VideoStatsDaily> TodayStats)> LoadExistingAsync(
        IReadOnlyList<VideoDto> dtos, DateOnly today, CancellationToken ct)
    {
        var videos = new Dictionary<string, Video>();
        var todayStats = new Dictionary<string, VideoStatsDaily>();

        foreach (var chunk in dtos.Chunk(DbBatch.Size))
        {
            var ids = chunk.Select(d => d.VideoId).ToList();

            foreach (var video in await db.Videos.Where(v => ids.Contains(v.VideoId)).ToListAsync(ct))
                videos[video.VideoId] = video;

            foreach (var stats in await db.VideoStatsDailies
                         .Where(s => s.SnapshotDate == today && ids.Contains(s.VideoId))
                         .ToListAsync(ct))
                todayStats[stats.VideoId] = stats;
        }

        return (videos, todayStats);
    }

    private Video Add(VideoDto dto, CollectionRun run)
    {
        var video = new Video
        {
            VideoId = dto.VideoId,
            Metadata = dto.Metadata,
            Status = CollectionStatus.Available,
            UpdatedAt = time.UtcNow
        };
        ApplyStats(video, dto);
        db.Videos.Add(video);

        AddMetadataHistory(dto, run);
        AddStatusHistory(dto.VideoId, CollectionStatus.Available, run);
        return video;
    }

    // 메타데이터가 바뀌었으면 true
    private bool Update(Video video, VideoDto dto, CollectionRun run)
    {
        var metadataChanged = video.Metadata != dto.Metadata;
        if (metadataChanged)
        {
            video.Metadata = dto.Metadata;
            AddMetadataHistory(dto, run);
        }

        ApplyStats(video, dto);
        video.UpdatedAt = time.UtcNow;
        SetStatus(video, CollectionStatus.Available, run);
        return metadataChanged;
    }

    private bool SetStatus(Video video, CollectionStatus status, CollectionRun run)
    {
        if (video.Status == status)
            return false;

        video.Status = status;
        video.UpdatedAt = time.UtcNow;
        AddStatusHistory(video.VideoId, status, run);
        return true;
    }

    private void UpsertStats(Dictionary<string, VideoStatsDaily> todayStats, VideoDto dto, CollectionRun run)
    {
        if (!todayStats.TryGetValue(dto.VideoId, out var stats))
        {
            stats = new VideoStatsDaily { VideoId = dto.VideoId, SnapshotDate = run.SnapshotDate, RunId = run.Id };
            db.VideoStatsDailies.Add(stats);
            todayStats[dto.VideoId] = stats;
        }

        stats.ViewCount = dto.ViewCount;
        stats.LikeCount = dto.LikeCount;
        stats.CommentCount = dto.CommentCount;
        stats.RunId = run.Id;
    }

    private static void ApplyStats(Video video, VideoDto dto)
    {
        video.ViewCount = dto.ViewCount;
        video.LikeCount = dto.LikeCount;
        video.CommentCount = dto.CommentCount;
    }

    private void AddMetadataHistory(VideoDto dto, CollectionRun run) =>
        db.VideoMetadataHistories.Add(new VideoMetadataHistory
        {
            VideoId = dto.VideoId,
            Metadata = dto.Metadata,
            RecordedDate = run.SnapshotDate,
            RunId = run.Id
        });

    private void AddStatusHistory(string videoId, CollectionStatus status, CollectionRun run) =>
        db.VideoStatusHistories.Add(new VideoStatusHistory
        {
            VideoId = videoId,
            Status = status,
            RecordedDate = run.SnapshotDate,
            RunId = run.Id
        });
}
