using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.YouTube;

namespace YoutubeStatKeeper.Service.Workers.Collection;

/// <summary>
/// 영상 쪽 DB 쓰기를 모두 맡는 기록기입니다.
/// 상태가 바뀔 때마다 상태 이력을, 메타데이터가 바뀔 때마다 메타데이터 이력을 남깁니다.
/// </summary>
/// <param name="dbContext">쓰기를 모을 DB 컨텍스트. 저장은 호출자가 합니다.</param>
/// <param name="time">갱신 시각에 쓰는 시계.</param>
public class VideoWriter(AppDbContext dbContext, TimeProvider time)
{
    /// <summary>
    /// API가 반환한 영상을 추가하거나 갱신하고, 오늘자 통계 행을 씁니다.
    /// </summary>
    /// <param name="dtos">API가 반환한 영상.</param>
    /// <param name="run">이번 run.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>추가·메타데이터 변경 집계.</returns>
    public async Task<UpsertResult> UpsertAsync(IReadOnlyList<VideoDto> dtos, CollectionRun run, CancellationToken cancellationToken)
    {
        // 기존 영상과 오늘자 통계를 한꺼번에 읽어 둡니다.
        var (videos, todayStats) = await LoadExistingAsync(dtos, run.SnapshotDate, cancellationToken);
        int newCount = 0;
        int metadataChangeCount = 0;

        // 영상마다 반영합니다.
        foreach (VideoDto dto in dtos)
        {
            // 이미 있는 영상인가요?
            if (videos.TryGetValue(dto.VideoId, out Video? video))
            {
                // 예 - 갱신하고 메타데이터 변경을 셉니다.
                if (Update(video, dto, run))
                    metadataChangeCount++;
            }
            else
            {
                // 아니요 - 새로 추가합니다.
                videos[dto.VideoId] = Add(dto, run);
                newCount++;
            }

            UpsertStats(todayStats, dto, run);
        }

        return new UpsertResult(newCount, metadataChangeCount);
    }

    /// <summary>
    /// 영상들의 상태를 바꾸고, 실제로 바뀐 영상마다 상태 이력을 남깁니다.
    /// </summary>
    /// <param name="videoIds">상태를 바꿀 영상 ID.</param>
    /// <param name="status">바꿀 상태.</param>
    /// <param name="run">이번 run.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>상태가 바뀐 영상 수.</returns>
    public async Task<int> TransitionAsync(
        IReadOnlyCollection<string> videoIds, CollectionStatus status, CollectionRun run, CancellationToken cancellationToken)
    {
        // 상태가 다른 영상만 묶음별로 읽어 바꿉니다.
        int transitions = 0;
        foreach (string[] chunk in videoIds.Chunk(DbBatch.Size))
        {
            List<Video> videos = await dbContext.Videos
                .Where(v => chunk.Contains(v.VideoId) && v.Status != status)
                .ToListAsync(cancellationToken);
            foreach (Video video in videos)
            {
                if (SetStatus(video, status, run))
                    transitions++;
            }
        }

        return transitions;
    }

    /// <summary>
    /// 추적 목록에 없는 영상을 모두 추적 제외로 바꿉니다.
    /// </summary>
    /// <param name="trackedIds">이번에 추적하는 영상 ID.</param>
    /// <param name="run">이번 run.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>추적 제외로 바뀐 영상 수.</returns>
    public async Task<int> UntrackAllExceptAsync(IReadOnlySet<string> trackedIds, CollectionRun run, CancellationToken cancellationToken)
    {
        // 아직 추적 제외가 아닌 영상을 후보로 읽습니다.
        List<string> candidateIds = await dbContext.Videos
            .Where(v => v.Status != CollectionStatus.Untracked)
            .Select(v => v.VideoId)
            .ToListAsync(cancellationToken);

        // 추적 목록에 없는 후보만 바꿉니다.
        return await TransitionAsync(
            candidateIds.Where(id => !trackedIds.Contains(id)).ToList(), CollectionStatus.Untracked, run, cancellationToken);
    }

    /// <summary>
    /// 같은 날 다시 수집했을 때, 이번 run이 쓰지 않은 오늘자 행(소스에서 빠졌거나 조회 실패한 항목)을 지웁니다.
    /// </summary>
    /// <param name="run">이번 run.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>지운 행 수.</returns>
    public Task<int> RemoveStaleStatsAsync(CollectionRun run, CancellationToken cancellationToken) =>
        dbContext.VideoStatsDailies
            .Where(s => s.SnapshotDate == run.SnapshotDate && s.RunId != run.Id)
            .ExecuteDeleteAsync(cancellationToken);

    /// <summary>
    /// 반영할 영상의 기존 행과 오늘자 통계 행을 묶음별로 읽습니다.
    /// </summary>
    /// <param name="dtos">반영할 영상.</param>
    /// <param name="today">오늘 스냅숏 날짜(KST).</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>영상 ID별 기존 영상과 오늘자 통계.</returns>
    private async Task<(Dictionary<string, Video> Videos, Dictionary<string, VideoStatsDaily> TodayStats)> LoadExistingAsync(
        IReadOnlyList<VideoDto> dtos, DateOnly today, CancellationToken cancellationToken)
    {
        var videos = new Dictionary<string, Video>();
        var todayStats = new Dictionary<string, VideoStatsDaily>();

        // IN 절이 너무 길어지지 않게 묶음별로 읽습니다.
        foreach (VideoDto[] chunk in dtos.Chunk(DbBatch.Size))
        {
            var ids = chunk.Select(d => d.VideoId).ToList();

            foreach (Video video in await dbContext.Videos.Where(v => ids.Contains(v.VideoId)).ToListAsync(cancellationToken))
                videos[video.VideoId] = video;

            foreach (VideoStatsDaily stats in await dbContext.VideoStatsDailies
                         .Where(s => s.SnapshotDate == today && ids.Contains(s.VideoId))
                         .ToListAsync(cancellationToken))
                todayStats[stats.VideoId] = stats;
        }

        return (videos, todayStats);
    }

    /// <summary>
    /// 새 영상을 추가하고, 첫 메타데이터 이력과 Available 상태 이력을 남깁니다.
    /// </summary>
    /// <param name="dto">추가할 영상.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>추가한 영상.</returns>
    private Video Add(VideoDto dto, CollectionRun run)
    {
        // 영상 행을 추가합니다.
        var video = new Video
        {
            VideoId = dto.VideoId,
            Metadata = dto.Metadata,
            Status = CollectionStatus.Available,
            UpdatedAt = time.UtcNow
        };
        ApplyStats(video, dto);
        dbContext.Videos.Add(video);

        // 첫 이력을 남깁니다.
        AddMetadataHistory(dto, run);
        AddStatusHistory(dto.VideoId, CollectionStatus.Available, run);
        return video;
    }

    /// <summary>
    /// 기존 영상을 갱신합니다. 메타데이터가 바뀌었으면 이력을 남기고, 상태는 Available로 되돌립니다.
    /// </summary>
    /// <param name="video">기존 영상.</param>
    /// <param name="dto">API가 반환한 영상.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>메타데이터가 바뀌었으면 true, 아니면 false.</returns>
    private bool Update(Video video, VideoDto dto, CollectionRun run)
    {
        // 메타데이터가 바뀌었으면 바꾸고 이력을 남깁니다.
        bool metadataChanged = video.Metadata != dto.Metadata;
        if (metadataChanged)
        {
            video.Metadata = dto.Metadata;
            AddMetadataHistory(dto, run);
        }

        // 통계와 상태를 갱신합니다.
        ApplyStats(video, dto);
        video.UpdatedAt = time.UtcNow;
        SetStatus(video, CollectionStatus.Available, run);
        return metadataChanged;
    }

    /// <summary>
    /// 영상의 상태를 바꾸고 상태 이력을 남깁니다.
    /// </summary>
    /// <param name="video">대상 영상.</param>
    /// <param name="status">바꿀 상태.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>상태가 바뀌었으면 true, 이미 같은 상태였으면 false.</returns>
    private bool SetStatus(Video video, CollectionStatus status, CollectionRun run)
    {
        // 이미 같은 상태면 이력을 남기지 않습니다.
        if (video.Status == status)
            return false;

        // 상태를 바꾸고 이력을 남깁니다.
        video.Status = status;
        video.UpdatedAt = time.UtcNow;
        AddStatusHistory(video.VideoId, status, run);
        return true;
    }

    /// <summary>
    /// 영상의 오늘자 통계 행을 쓰고, 이번 run이 쓴 행으로 표시합니다.
    /// </summary>
    /// <param name="todayStats">영상 ID별 오늘자 통계. 새로 만든 행을 더합니다.</param>
    /// <param name="dto">API가 반환한 영상.</param>
    /// <param name="run">이번 run.</param>
    private void UpsertStats(Dictionary<string, VideoStatsDaily> todayStats, VideoDto dto, CollectionRun run)
    {
        // 오늘자 행이 없으면 만듭니다.
        if (todayStats.TryGetValue(dto.VideoId, out VideoStatsDaily? stats) is false)
        {
            stats = new VideoStatsDaily { VideoId = dto.VideoId, SnapshotDate = run.SnapshotDate, RunId = run.Id };
            dbContext.VideoStatsDailies.Add(stats);
            todayStats[dto.VideoId] = stats;
        }

        // 통계를 씁니다.
        stats.ViewCount = dto.ViewCount;
        stats.LikeCount = dto.LikeCount;
        stats.CommentCount = dto.CommentCount;
        stats.RunId = run.Id;
    }

    /// <summary>
    /// API가 반환한 통계를 영상 행에 옮깁니다.
    /// </summary>
    /// <param name="video">대상 영상.</param>
    /// <param name="dto">API가 반환한 영상.</param>
    private static void ApplyStats(Video video, VideoDto dto)
    {
        video.ViewCount = dto.ViewCount;
        video.LikeCount = dto.LikeCount;
        video.CommentCount = dto.CommentCount;
    }

    /// <summary>
    /// 영상 메타데이터 이력을 남깁니다.
    /// </summary>
    /// <param name="dto">기록할 영상.</param>
    /// <param name="run">이번 run.</param>
    private void AddMetadataHistory(VideoDto dto, CollectionRun run) =>
        dbContext.VideoMetadataHistories.Add(new VideoMetadataHistory
        {
            VideoId = dto.VideoId,
            Metadata = dto.Metadata,
            RecordedDate = run.SnapshotDate,
            RunId = run.Id
        });

    /// <summary>
    /// 영상 상태 이력을 남깁니다.
    /// </summary>
    /// <param name="videoId">대상 영상 ID.</param>
    /// <param name="status">바뀐 뒤의 상태.</param>
    /// <param name="run">이번 run.</param>
    private void AddStatusHistory(string videoId, CollectionStatus status, CollectionRun run) =>
        dbContext.VideoStatusHistories.Add(new VideoStatusHistory
        {
            VideoId = videoId,
            Status = status,
            RecordedDate = run.SnapshotDate,
            RunId = run.Id
        });
}
