using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;

namespace YoutubeStatKeeper.Service.Workers.Collection;

// DB만 다룬다. 스냅샷을 단일 트랜잭션으로 반영하고 run을 Succeeded로 끝낸다.
// 실패하면 트랜잭션 전체가 롤백되어 다음 run이 같은 전이를 다시 감지한다.
public class CollectionApplier(
    AppDbContext db,
    VideoUpserter videoUpserter,
    ChannelUpserter channelUpserter,
    ILogger<CollectionApplier> logger)
{
    // IN 절 하나에 넣을 ID 수
    internal const int DbBatchSize = 500;

    public async Task ApplyAsync(CollectionRun run, CollectionSnapshot snapshot, CancellationToken ct)
    {
        var today = run.SnapshotDate;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        run.SourceCount = snapshot.SourceIds.Count;
        run.QuotaUnits = snapshot.QuotaUnits;

        // 1. Videos returned by the API
        foreach (var chunk in snapshot.Videos.Chunk(DbBatchSize))
            await videoUpserter.PrefetchAsync(chunk, today, ct);

        foreach (var dto in snapshot.Videos)
        {
            var result = await videoUpserter.ProcessAsync(dto, today, run.Id, ct);
            if (result.IsNew) run.NewVideoCount++;
            if (result.MetadataChanged) run.VideoMetadataChangeCount++;
        }

        // 2. Videos in the source but not returned by the API
        var returnedVideoIds = snapshot.Videos.Select(v => v.VideoId).ToHashSet();
        var unavailableVideoIds = snapshot.SourceIds.Where(id => !returnedVideoIds.Contains(id)).ToList();
        var videoUnavailable = await MarkUnavailableVideosAsync(unavailableVideoIds, run, ct);

        // 3. Channels returned by the API
        var referencedChannelIds = CollectionFetcher.ReferencedChannelIds(snapshot.Videos).ToHashSet();
        foreach (var chunk in snapshot.Channels.Chunk(DbBatchSize))
            await channelUpserter.PrefetchAsync(chunk, today, ct);

        foreach (var dto in snapshot.Channels)
        {
            var result = await channelUpserter.ProcessAsync(dto, today, run.Id, ct);
            if (result.IsNew) run.NewChannelCount++;
            if (result.MetadataChanged) run.ChannelMetadataChangeCount++;
        }

        // 4. Channels referenced by a returned video but not returned by the API
        var returnedChannelIds = snapshot.Channels.Select(c => c.ChannelId).ToHashSet();
        var unavailableChannelIds = referencedChannelIds.Where(id => !returnedChannelIds.Contains(id)).ToList();
        var channelUnavailable = await MarkUnavailableChannelsAsync(unavailableChannelIds, run, ct);

        // 5. Items no longer in the source / no longer referenced
        var videoUntracked = await SweepUntrackedVideosAsync(snapshot.SourceIds.ToHashSet(), run, ct);
        var channelUntracked = await SweepUntrackedChannelsAsync(referencedChannelIds, run, ct);

        run.VideoCount = snapshot.Videos.Count;
        run.ChannelCount = referencedChannelIds.Count;
        run.UnavailableTransitionCount = videoUnavailable + channelUnavailable;
        run.UntrackedTransitionCount = videoUntracked + channelUntracked;

        await db.SaveChangesAsync(ct);
        await RemoveStaleStatsAsync(run, ct);

        run.Status = CollectionRunStatus.Succeeded;
        run.FinishedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<int> MarkUnavailableVideosAsync(IReadOnlyList<string> videoIds, CollectionRun run, CancellationToken ct)
    {
        var transitions = 0;
        foreach (var chunk in videoIds.Chunk(DbBatchSize))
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
                    RecordedDate = run.SnapshotDate,
                    RunId = run.Id
                });
                transitions++;
            }
        }

        if (transitions > 0)
            logger.LogInformation("영상 {Count}개를 사용할 수 없음으로 표시했습니다", transitions);

        return transitions;
    }

    private async Task<int> MarkUnavailableChannelsAsync(IReadOnlyList<string> channelIds, CollectionRun run, CancellationToken ct)
    {
        var transitions = 0;
        foreach (var chunk in channelIds.Chunk(DbBatchSize))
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
                    RecordedDate = run.SnapshotDate,
                    RunId = run.Id
                });
                transitions++;
            }
        }

        if (transitions > 0)
            logger.LogInformation("채널 {Count}개를 사용할 수 없음으로 표시했습니다", transitions);

        return transitions;
    }

    private async Task<int> SweepUntrackedVideosAsync(IReadOnlySet<string> sourceIds, CollectionRun run, CancellationToken ct)
    {
        var candidateIds = await db.Videos
            .Where(v => v.Status != CollectionStatus.Untracked)
            .Select(v => v.VideoId)
            .ToListAsync(ct);
        var sweepIds = candidateIds.Where(id => !sourceIds.Contains(id)).ToList();

        var transitions = 0;
        foreach (var chunk in sweepIds.Chunk(DbBatchSize))
        {
            var candidates = await db.Videos
                .Where(v => chunk.Contains(v.VideoId))
                .ToListAsync(ct);
            foreach (var video in candidates)
            {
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

    private async Task<int> SweepUntrackedChannelsAsync(IReadOnlySet<string> referencedChannelIds, CollectionRun run, CancellationToken ct)
    {
        var candidateIds = await db.Channels
            .Where(c => c.Status != CollectionStatus.Untracked)
            .Select(c => c.ChannelId)
            .ToListAsync(ct);
        var sweepIds = candidateIds.Where(id => !referencedChannelIds.Contains(id)).ToList();

        var transitions = 0;
        foreach (var chunk in sweepIds.Chunk(DbBatchSize))
        {
            var candidates = await db.Channels
                .Where(c => chunk.Contains(c.ChannelId))
                .ToListAsync(ct);
            foreach (var channel in candidates)
            {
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

    // 오늘자 통계 중 이번 run이 쓰지 않은 행(소스에서 빠졌거나 조회 실패한 항목)을 지운다.
    // 같은 날 두 번 이상 수집했을 때만 생긴다.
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
}
