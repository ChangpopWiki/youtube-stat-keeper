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
    CollectionSummaryWriter summaryWriter,
    ILogger<CollectionService> logger)
{
    private const int ChunkSize = 50;

    public async Task RunAsync(bool force = false, CancellationToken ct = default)
    {
        var today = KstDate.Today;
        var startedAt = DateTime.UtcNow;

        // Re-run prevention (bypassed by --collect-now which forces a fresh run)
        if (!force && await db.VideoStatsDailies.AnyAsync(v => v.SnapshotDate == today, ct))
        {
            logger.LogInformation("오늘 수집이 이미 존재합니다. 건너뜁니다.");
            return;
        }

        if (force)
        {
            logger.LogInformation("{Date:yyyy-MM-dd} 강제 재수집. 기존 행을 그대로 갱신합니다.", today);
        }

        logger.LogInformation("{Date:yyyy-MM-dd} 수집을 시작합니다", today);

        // 1. Get tracked video IDs
        var trackedIds = await videoIdSource.GetTrackedVideoIdsAsync(ct);
        logger.LogInformation("추적 중인 영상 ID {Count}개를 가져왔습니다", trackedIds.Count);

        // 2. Collect videos in chunks
        var collectedVideos = new List<VideoDto>();
        var quotaUnits = 0;
        foreach (var chunk in Chunk(trackedIds, ChunkSize))
        {
            var videos = await retryPolicy.ExecuteAsync(() => youTubeClient.GetVideosAsync(chunk, ct), ct);
            quotaUnits++;
            collectedVideos.AddRange(videos);

            // 처리 단계에서 항목별 조회를 하지 않도록 기존 행을 청크 단위로 미리 읽는다.
            await videoUpserter.PrefetchAsync(videos, today, ct);
        }

        // 3. Mark unavailable videos (transition only; flags + history commit together at SaveChanges)
        var collectedIds = collectedVideos.Select(v => v.VideoId).ToHashSet();
        var unavailableIds = trackedIds.Where(id => !collectedIds.Contains(id)).ToList();

        var videoUnavailableTransitions = 0;
        foreach (var chunk in Chunk(unavailableIds, ChunkSize))
        {
            var candidates = await db.Videos
                .Where(v => chunk.Contains(v.VideoId))
                .ToListAsync(ct);
            foreach (var video in candidates)
            {
                if (!video.IsAvailable && video.IsTracked)
                    continue; // already Unavailable

                video.IsAvailable = false;
                video.IsTracked = true;
                video.UpdatedAt = DateTime.UtcNow;
                db.VideoStatusHistories.Add(new VideoStatusHistory
                {
                    VideoId = video.VideoId,
                    Status = CollectionStatus.Unavailable,
                    RecordedDate = today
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
        var newVideos = 0;
        var videoMetadataChanges = 0;
        foreach (var videoDto in collectedVideos)
        {
            var result = await videoUpserter.ProcessAsync(videoDto, today, ct);
            if (result.IsNew) newVideos++;
            if (result.MetadataChanged) videoMetadataChanges++;
            if (!string.IsNullOrEmpty(videoDto.ChannelId))
                channelIds.Add(videoDto.ChannelId);
        }

        // 5. Collect channels
        var newChannels = 0;
        var channelMetadataChanges = 0;
        var collectedChannelIds = new HashSet<string>();
        if (channelIds.Count > 0)
        {
            var collectedChannels = new List<ChannelDto>();
            foreach (var chunk in Chunk(channelIds.ToList(), ChunkSize))
            {
                var channels = await retryPolicy.ExecuteAsync(() => youTubeClient.GetChannelsAsync(chunk, ct), ct);
                quotaUnits++;
                collectedChannels.AddRange(channels);

                await channelUpserter.PrefetchAsync(channels, today, ct);
            }

            foreach (var channelDto in collectedChannels)
            {
                collectedChannelIds.Add(channelDto.ChannelId);
                var result = await channelUpserter.ProcessAsync(channelDto, today, ct);
                if (result.IsNew) newChannels++;
                if (result.MetadataChanged) channelMetadataChanges++;
            }
        }

        // 6. Mark unavailable channels (referenced by a collected video but not returned by the API)
        var unavailableChannelIds = channelIds.Where(id => !collectedChannelIds.Contains(id)).ToList();
        var channelUnavailableTransitions = 0;
        foreach (var chunk in Chunk(unavailableChannelIds, ChunkSize))
        {
            var candidates = await db.Channels
                .Where(c => chunk.Contains(c.ChannelId))
                .ToListAsync(ct);
            foreach (var channel in candidates)
            {
                if (!channel.IsAvailable && channel.IsTracked)
                    continue; // already Unavailable

                channel.IsAvailable = false;
                channel.IsTracked = true;
                channel.UpdatedAt = DateTime.UtcNow;
                db.ChannelStatusHistories.Add(new ChannelStatusHistory
                {
                    ChannelId = channel.ChannelId,
                    Status = CollectionStatus.Unavailable,
                    RecordedDate = today
                });
                channelUnavailableTransitions++;
            }
        }

        if (channelUnavailableTransitions > 0)
        {
            logger.LogInformation("채널 {Count}개를 사용할 수 없음으로 표시했습니다", channelUnavailableTransitions);
        }

        // 7. Sweep untracked items (in source no longer / no longer referenced)
        var videoUntrackedTransitions = await SweepUntrackedVideosAsync(trackedIds, today, ct);
        var channelUntrackedTransitions = await SweepUntrackedChannelsAsync(channelIds, today, ct);

        await db.SaveChangesAsync(ct);

        if (force)
            await RemoveStaleStatsAsync(today, collectedIds, collectedChannelIds, ct);

        var duration = DateTime.UtcNow - startedAt;
        logger.LogInformation("수집 완료. 영상 {VideoCount}개 (신규 {NewVideos}, 메타데이터 변경 {VideoMetaChanges}), 채널 {ChannelCount}개 (신규 {NewChannels}, 메타데이터 변경 {ChannelMetaChanges}), 이용 불가 전이 {UnavailableTransitions}, 추적 제외 {UntrackedTransitions}, 쿼터 {QuotaUnits}유닛, 소요 {DurationSeconds:F1}초",
            collectedVideos.Count, newVideos, videoMetadataChanges, channelIds.Count, newChannels, channelMetadataChanges,
            videoUnavailableTransitions + channelUnavailableTransitions,
            videoUntrackedTransitions + channelUntrackedTransitions,
            quotaUnits, duration.TotalSeconds);

        await summaryWriter.WriteAsync(new CollectionSummary
        {
            VideoCount = collectedVideos.Count,
            NewVideoCount = newVideos,
            VideoMetadataChangeCount = videoMetadataChanges,
            ChannelCount = channelIds.Count,
            NewChannelCount = newChannels,
            ChannelMetadataChangeCount = channelMetadataChanges,
            UnavailableTransitions = videoUnavailableTransitions + channelUnavailableTransitions,
            UntrackedTransitions = videoUntrackedTransitions + channelUntrackedTransitions,
            QuotaUnits = quotaUnits,
            DurationSeconds = duration.TotalSeconds,
        });
    }

    // Marks videos still flagged as tracked but absent from this run's source list.
    private async Task<int> SweepUntrackedVideosAsync(
        IReadOnlyList<string> trackedIds,
        DateOnly today,
        CancellationToken ct)
    {
        var trackedSet = trackedIds.ToHashSet();
        var candidateIds = await db.Videos
            .Where(v => v.IsTracked)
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
                if (!video.IsTracked)
                    continue;

                video.IsTracked = false;
                video.UpdatedAt = DateTime.UtcNow;
                db.VideoStatusHistories.Add(new VideoStatusHistory
                {
                    VideoId = video.VideoId,
                    Status = CollectionStatus.Untracked,
                    RecordedDate = today
                });
                transitions++;
            }
        }

        if (transitions > 0)
            logger.LogInformation("영상 {Count}개를 추적 제외했습니다", transitions);

        return transitions;
    }

    // Marks channels still flagged as tracked but no longer referenced by any collected video.
    private async Task<int> SweepUntrackedChannelsAsync(
        IReadOnlySet<string> referencedChannelIds,
        DateOnly today,
        CancellationToken ct)
    {
        var candidateIds = await db.Channels
            .Where(c => c.IsTracked)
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
                if (!channel.IsTracked)
                    continue;

                channel.IsTracked = false;
                channel.UpdatedAt = DateTime.UtcNow;
                db.ChannelStatusHistories.Add(new ChannelStatusHistory
                {
                    ChannelId = channel.ChannelId,
                    Status = CollectionStatus.Untracked,
                    RecordedDate = today
                });
                transitions++;
            }
        }

        if (transitions > 0)
            logger.LogInformation("채널 {Count}개를 추적 제외했습니다", transitions);

        return transitions;
    }

    // Removes today's rows that this run did not refresh (e.g. items dropped from the source).
    // Runs only after a successful collection, so a failed run never destroys today's data.
    private async Task RemoveStaleStatsAsync(
        DateOnly today,
        IReadOnlySet<string> collectedVideoIds,
        IReadOnlySet<string> collectedChannelIds,
        CancellationToken ct)
    {
        var staleVideoIds = (await db.VideoStatsDailies
                .Where(v => v.SnapshotDate == today)
                .Select(v => v.VideoId)
                .ToListAsync(ct))
            .Where(id => !collectedVideoIds.Contains(id))
            .ToList();

        var staleChannelIds = (await db.ChannelStatsDailies
                .Where(c => c.SnapshotDate == today)
                .Select(c => c.ChannelId)
                .ToListAsync(ct))
            .Where(id => !collectedChannelIds.Contains(id))
            .ToList();

        var removed = 0;
        foreach (var chunk in Chunk(staleVideoIds, ChunkSize))
        {
            removed += await db.VideoStatsDailies
                .Where(v => v.SnapshotDate == today && chunk.Contains(v.VideoId))
                .ExecuteDeleteAsync(ct);
        }

        foreach (var chunk in Chunk(staleChannelIds, ChunkSize))
        {
            removed += await db.ChannelStatsDailies
                .Where(c => c.SnapshotDate == today && chunk.Contains(c.ChannelId))
                .ExecuteDeleteAsync(ct);
        }

        if (removed > 0)
            logger.LogInformation("오늘 강제 재수집에서 오래된 행 {Count}개를 제거했습니다.", removed);
    }

    internal static IEnumerable<List<T>> Chunk<T>(IReadOnlyList<T> source, int size)
    {
        for (var i = 0; i < source.Count; i += size)
        {
            yield return source.Skip(i).Take(size).ToList();
        }
    }
}
