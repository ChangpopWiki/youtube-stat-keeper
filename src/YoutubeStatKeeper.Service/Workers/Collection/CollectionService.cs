using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.VideoSource;
using YoutubeStatKeeper.Core.YouTube;

namespace YoutubeStatKeeper.Service.Workers.Collection;

public class CollectionService(
    AppDbContext db,
    IVideoIdSource videoIdSource,
    IYouTubeClient youTubeClient,
    VideoUpserter videoUpserter,
    ChannelUpserter channelUpserter,
    RetryPolicy retryPolicy,
    ILogger<CollectionService> logger)
{
    private const int ChunkSize = 50;

    public async Task RunAsync(bool force = false, CancellationToken ct = default)
    {
        var today = KstDate.Today;

        // Re-run prevention (bypassed by --collect-now which forces a fresh run)
        if (!force && await db.CollectionRuns.AnyAsync(
                r => r.SnapshotDate == today && r.Status == CollectionRunStatus.Succeeded, ct))
        {
            logger.LogInformation("오늘 수집이 이미 존재합니다. 건너뜁니다.");
            return;
        }

        var run = new CollectionRun
        {
            SnapshotDate = today,
            Trigger = force ? CollectionRunTrigger.Manual : CollectionRunTrigger.Scheduled,
            Status = CollectionRunStatus.Running,
            StartedAt = DateTime.UtcNow
        };
        db.CollectionRuns.Add(run);
        await db.SaveChangesAsync(ct);

        try
        {
            await CollectAsync(run, ct);
        }
        catch (Exception ex)
        {
            await MarkFailedAsync(run.Id, ex);
            throw;
        }
    }

    private async Task CollectAsync(CollectionRun run, CancellationToken ct)
    {
        var today = run.SnapshotDate;
        logger.LogInformation("{Date:yyyy-MM-dd} 수집을 시작합니다 (run {RunId}, {Trigger})", today, run.Id, run.Trigger);

        // 1. Get tracked video IDs
        var trackedIds = await videoIdSource.GetTrackedVideoIdsAsync(ct);
        run.SourceCount = trackedIds.Count;
        logger.LogInformation("추적 중인 영상 ID {Count}개를 가져왔습니다", trackedIds.Count);

        // 2. Collect videos in chunks
        var collectedVideos = new List<VideoDto>();
        foreach (var chunk in Chunk(trackedIds, ChunkSize))
        {
            var videos = await retryPolicy.ExecuteAsync(() => youTubeClient.GetVideosAsync(chunk, ct), ct);
            run.QuotaUnits++;
            collectedVideos.AddRange(videos);

            // 처리 단계에서 항목별 조회를 하지 않도록 기존 행을 청크 단위로 미리 읽는다.
            await videoUpserter.PrefetchAsync(videos, today, ct);
        }

        // 3. Mark unavailable videos (in source but not returned by the API)
        var collectedIds = collectedVideos.Select(v => v.VideoId).ToHashSet();
        var unavailableIds = trackedIds.Where(id => !collectedIds.Contains(id)).ToList();

        var videoUnavailableTransitions = 0;
        foreach (var chunk in Chunk(unavailableIds, ChunkSize))
        {
            var candidates = await db.Videos
                .Where(v => chunk.Contains(v.VideoId) && v.Status != CollectionStatus.Unavailable)
                .ToListAsync(ct);
            foreach (var video in candidates)
            {
                video.Status = CollectionStatus.Unavailable;
                video.UpdatedAt = DateTime.UtcNow;
                db.VideoStatusHistories.Add(new VideoStatusHistory
                {
                    VideoId = video.VideoId,
                    Status = CollectionStatus.Unavailable,
                    RecordedDate = today,
                    RunId = run.Id
                });
                videoUnavailableTransitions++;
            }
        }

        if (videoUnavailableTransitions > 0)
        {
            logger.LogInformation("영상 {Count}개를 사용할 수 없음으로 표시했습니다", videoUnavailableTransitions);
        }

        // 4. Process collected videos
        var channelIds = new HashSet<string>();
        foreach (var videoDto in collectedVideos)
        {
            var result = await videoUpserter.ProcessAsync(videoDto, today, run.Id, ct);
            if (result.IsNew) run.NewVideoCount++;
            if (result.MetadataChanged) run.VideoMetadataChangeCount++;
            if (!string.IsNullOrEmpty(videoDto.ChannelId))
                channelIds.Add(videoDto.ChannelId);
        }

        // 5. Collect channels
        var collectedChannelIds = new HashSet<string>();
        if (channelIds.Count > 0)
        {
            var collectedChannels = new List<ChannelDto>();
            foreach (var chunk in Chunk(channelIds.ToList(), ChunkSize))
            {
                var channels = await retryPolicy.ExecuteAsync(() => youTubeClient.GetChannelsAsync(chunk, ct), ct);
                run.QuotaUnits++;
                collectedChannels.AddRange(channels);

                await channelUpserter.PrefetchAsync(channels, today, ct);
            }

            foreach (var channelDto in collectedChannels)
            {
                collectedChannelIds.Add(channelDto.ChannelId);
                var result = await channelUpserter.ProcessAsync(channelDto, today, run.Id, ct);
                if (result.IsNew) run.NewChannelCount++;
                if (result.MetadataChanged) run.ChannelMetadataChangeCount++;
            }
        }

        // 6. Mark unavailable channels (referenced by a collected video but not returned by the API)
        var unavailableChannelIds = channelIds.Where(id => !collectedChannelIds.Contains(id)).ToList();
        var channelUnavailableTransitions = 0;
        foreach (var chunk in Chunk(unavailableChannelIds, ChunkSize))
        {
            var candidates = await db.Channels
                .Where(c => chunk.Contains(c.ChannelId) && c.Status != CollectionStatus.Unavailable)
                .ToListAsync(ct);
            foreach (var channel in candidates)
            {
                channel.Status = CollectionStatus.Unavailable;
                channel.UpdatedAt = DateTime.UtcNow;
                db.ChannelStatusHistories.Add(new ChannelStatusHistory
                {
                    ChannelId = channel.ChannelId,
                    Status = CollectionStatus.Unavailable,
                    RecordedDate = today,
                    RunId = run.Id
                });
                channelUnavailableTransitions++;
            }
        }

        if (channelUnavailableTransitions > 0)
        {
            logger.LogInformation("채널 {Count}개를 사용할 수 없음으로 표시했습니다", channelUnavailableTransitions);
        }

        // 7. Sweep untracked items (in source no longer / no longer referenced)
        var videoUntrackedTransitions = await SweepUntrackedVideosAsync(trackedIds, run, ct);
        var channelUntrackedTransitions = await SweepUntrackedChannelsAsync(channelIds, run, ct);

        run.VideoCount = collectedVideos.Count;
        run.ChannelCount = channelIds.Count;
        run.UnavailableTransitionCount = videoUnavailableTransitions + channelUnavailableTransitions;
        run.UntrackedTransitionCount = videoUntrackedTransitions + channelUntrackedTransitions;

        // 반영·정리·run 완료 표시를 한 트랜잭션으로 묶어, 실패 시 오늘자 데이터를 건드리지 않는다.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.SaveChangesAsync(ct);
        await RemoveStaleStatsAsync(run, ct);

        run.Status = CollectionRunStatus.Succeeded;
        run.FinishedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        logger.LogInformation("수집 완료 (run {RunId}). 영상 {VideoCount}개 (신규 {NewVideos}, 메타데이터 변경 {VideoMetaChanges}), 채널 {ChannelCount}개 (신규 {NewChannels}, 메타데이터 변경 {ChannelMetaChanges}), 이용 불가 전이 {UnavailableTransitions}, 추적 제외 {UntrackedTransitions}, 쿼터 {QuotaUnits}유닛, 소요 {DurationSeconds:F1}초",
            run.Id, run.VideoCount, run.NewVideoCount, run.VideoMetadataChangeCount,
            run.ChannelCount, run.NewChannelCount, run.ChannelMetadataChangeCount,
            run.UnavailableTransitionCount, run.UntrackedTransitionCount,
            run.QuotaUnits, (run.FinishedAt.Value - run.StartedAt).TotalSeconds);
    }

    // 실패한 수집의 변경분은 버리고 run만 실패로 기록한다.
    private async Task MarkFailedAsync(int runId, Exception ex)
    {
        try
        {
            db.ChangeTracker.Clear();
            var run = await db.CollectionRuns.FindAsync([runId], CancellationToken.None);
            if (run is null)
                return;

            run.Status = CollectionRunStatus.Failed;
            run.FinishedAt = DateTime.UtcNow;
            run.Error = ex is OperationCanceledException ? "취소됨" : $"{ex.GetType().Name}: {ex.Message}";
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception markEx)
        {
            logger.LogError(markEx, "run {RunId}를 실패로 기록하지 못했습니다", runId);
        }
    }

    // Marks videos not yet Untracked but absent from this run's source list.
    private async Task<int> SweepUntrackedVideosAsync(
        IReadOnlyList<string> trackedIds,
        CollectionRun run,
        CancellationToken ct)
    {
        var trackedSet = trackedIds.ToHashSet();
        var candidateIds = await db.Videos
            .Where(v => v.Status != CollectionStatus.Untracked)
            .Select(v => v.VideoId)
            .ToListAsync(ct);
        var sweepIds = candidateIds.Where(id => !trackedSet.Contains(id)).ToList();

        var transitions = 0;
        foreach (var chunk in Chunk(sweepIds, ChunkSize))
        {
            var candidates = await db.Videos
                .Where(v => chunk.Contains(v.VideoId))
                .ToListAsync(ct);
            foreach (var video in candidates)
            {
                if (video.Status == CollectionStatus.Untracked)
                    continue;

                video.Status = CollectionStatus.Untracked;
                video.UpdatedAt = DateTime.UtcNow;
                db.VideoStatusHistories.Add(new VideoStatusHistory
                {
                    VideoId = video.VideoId,
                    Status = CollectionStatus.Untracked,
                    RecordedDate = run.SnapshotDate,
                    RunId = run.Id
                });
                transitions++;
            }
        }

        if (transitions > 0)
            logger.LogInformation("영상 {Count}개를 추적 제외했습니다", transitions);

        return transitions;
    }

    // Marks channels not yet Untracked and no longer referenced by any collected video.
    private async Task<int> SweepUntrackedChannelsAsync(
        IReadOnlySet<string> referencedChannelIds,
        CollectionRun run,
        CancellationToken ct)
    {
        var candidateIds = await db.Channels
            .Where(c => c.Status != CollectionStatus.Untracked)
            .Select(c => c.ChannelId)
            .ToListAsync(ct);
        var sweepIds = candidateIds.Where(id => !referencedChannelIds.Contains(id)).ToList();

        var transitions = 0;
        foreach (var chunk in Chunk(sweepIds, ChunkSize))
        {
            var candidates = await db.Channels
                .Where(c => chunk.Contains(c.ChannelId))
                .ToListAsync(ct);
            foreach (var channel in candidates)
            {
                if (channel.Status == CollectionStatus.Untracked)
                    continue;

                channel.Status = CollectionStatus.Untracked;
                channel.UpdatedAt = DateTime.UtcNow;
                db.ChannelStatusHistories.Add(new ChannelStatusHistory
                {
                    ChannelId = channel.ChannelId,
                    Status = CollectionStatus.Untracked,
                    RecordedDate = run.SnapshotDate,
                    RunId = run.Id
                });
                transitions++;
            }
        }

        if (transitions > 0)
            logger.LogInformation("채널 {Count}개를 추적 제외했습니다", transitions);

        return transitions;
    }

    // Removes today's rows that this run did not write (e.g. items dropped from the source).
    // Only happens when the same day is collected more than once.
    private async Task RemoveStaleStatsAsync(CollectionRun run, CancellationToken ct)
    {
        var removed = await db.VideoStatsDailies
            .Where(v => v.SnapshotDate == run.SnapshotDate && v.RunId != run.Id)
            .ExecuteDeleteAsync(ct);
        removed += await db.ChannelStatsDailies
            .Where(c => c.SnapshotDate == run.SnapshotDate && c.RunId != run.Id)
            .ExecuteDeleteAsync(ct);

        if (removed > 0)
            logger.LogInformation("이번 run이 갱신하지 않은 오늘자 통계 행 {Count}개를 제거했습니다.", removed);
    }

    internal static IEnumerable<List<T>> Chunk<T>(IReadOnlyList<T> source, int size)
    {
        for (var i = 0; i < source.Count; i += size)
        {
            yield return source.Skip(i).Take(size).ToList();
        }
    }
}
