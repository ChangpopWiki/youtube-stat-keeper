using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.YouTube;

namespace YoutubeStatKeeper.Service.Workers.Collection;

// 채널 쪽 DB 쓰기를 모두 맡는다. 상태가 바뀔 때마다 상태 이력을, 메타데이터가 바뀔 때마다 메타데이터 이력을 남긴다.
public class ChannelWriter(AppDbContext db, TimeProvider time)
{
    public async Task<UpsertResult> UpsertAsync(IReadOnlyList<ChannelDto> dtos, CollectionRun run, CancellationToken ct)
    {
        var (channels, todayStats) = await LoadExistingAsync(dtos, run.SnapshotDate, ct);
        var newCount = 0;
        var metadataChangeCount = 0;

        foreach (var dto in dtos)
        {
            if (channels.TryGetValue(dto.ChannelId, out var channel))
            {
                if (Update(channel, dto, run))
                    metadataChangeCount++;
            }
            else
            {
                channels[dto.ChannelId] = Add(dto, run);
                newCount++;
            }

            UpsertStats(todayStats, dto, run);
        }

        return new UpsertResult(newCount, metadataChangeCount);
    }

    public async Task<int> TransitionAsync(
        IReadOnlyCollection<string> channelIds, CollectionStatus status, CollectionRun run, CancellationToken ct)
    {
        var transitions = 0;
        foreach (var chunk in channelIds.Chunk(DbBatch.Size))
        {
            var channels = await db.Channels
                .Where(c => chunk.Contains(c.ChannelId) && c.Status != status)
                .ToListAsync(ct);
            foreach (var channel in channels)
            {
                if (SetStatus(channel, status, run))
                    transitions++;
            }
        }

        return transitions;
    }

    public async Task<int> UntrackAllExceptAsync(IReadOnlySet<string> trackedIds, CollectionRun run, CancellationToken ct)
    {
        var candidateIds = await db.Channels
            .Where(c => c.Status != CollectionStatus.Untracked)
            .Select(c => c.ChannelId)
            .ToListAsync(ct);

        return await TransitionAsync(
            candidateIds.Where(id => !trackedIds.Contains(id)).ToList(), CollectionStatus.Untracked, run, ct);
    }

    // 같은 날 다시 수집했을 때, 이번 run이 쓰지 않은 오늘자 행(소스에서 빠졌거나 조회 실패한 항목)을 지운다.
    public Task<int> RemoveStaleStatsAsync(CollectionRun run, CancellationToken ct) =>
        db.ChannelStatsDailies
            .Where(s => s.SnapshotDate == run.SnapshotDate && s.RunId != run.Id)
            .ExecuteDeleteAsync(ct);

    private async Task<(Dictionary<string, Channel> Channels, Dictionary<string, ChannelStatsDaily> TodayStats)> LoadExistingAsync(
        IReadOnlyList<ChannelDto> dtos, DateOnly today, CancellationToken ct)
    {
        var channels = new Dictionary<string, Channel>();
        var todayStats = new Dictionary<string, ChannelStatsDaily>();

        foreach (var chunk in dtos.Chunk(DbBatch.Size))
        {
            var ids = chunk.Select(d => d.ChannelId).ToList();

            foreach (var channel in await db.Channels.Where(c => ids.Contains(c.ChannelId)).ToListAsync(ct))
                channels[channel.ChannelId] = channel;

            foreach (var stats in await db.ChannelStatsDailies
                         .Where(s => s.SnapshotDate == today && ids.Contains(s.ChannelId))
                         .ToListAsync(ct))
                todayStats[stats.ChannelId] = stats;
        }

        return (channels, todayStats);
    }

    private Channel Add(ChannelDto dto, CollectionRun run)
    {
        var channel = new Channel
        {
            ChannelId = dto.ChannelId,
            Metadata = dto.Metadata,
            Status = CollectionStatus.Available,
            UpdatedAt = time.UtcNow
        };
        ApplyStats(channel, dto);
        db.Channels.Add(channel);

        AddMetadataHistory(dto, run);
        AddStatusHistory(dto.ChannelId, CollectionStatus.Available, run);
        return channel;
    }

    // 메타데이터가 바뀌었으면 true
    private bool Update(Channel channel, ChannelDto dto, CollectionRun run)
    {
        var metadataChanged = channel.Metadata != dto.Metadata;
        if (metadataChanged)
        {
            channel.Metadata = dto.Metadata;
            AddMetadataHistory(dto, run);
        }

        ApplyStats(channel, dto);
        channel.UpdatedAt = time.UtcNow;
        SetStatus(channel, CollectionStatus.Available, run);
        return metadataChanged;
    }

    private bool SetStatus(Channel channel, CollectionStatus status, CollectionRun run)
    {
        if (channel.Status == status)
            return false;

        channel.Status = status;
        channel.UpdatedAt = time.UtcNow;
        AddStatusHistory(channel.ChannelId, status, run);
        return true;
    }

    private void UpsertStats(Dictionary<string, ChannelStatsDaily> todayStats, ChannelDto dto, CollectionRun run)
    {
        if (!todayStats.TryGetValue(dto.ChannelId, out var stats))
        {
            stats = new ChannelStatsDaily { ChannelId = dto.ChannelId, SnapshotDate = run.SnapshotDate, RunId = run.Id };
            db.ChannelStatsDailies.Add(stats);
            todayStats[dto.ChannelId] = stats;
        }

        stats.SubscriberCount = dto.SubscriberCount;
        stats.ViewCount = dto.ViewCount;
        stats.VideoCount = dto.VideoCount;
        stats.RunId = run.Id;
    }

    private static void ApplyStats(Channel channel, ChannelDto dto)
    {
        channel.SubscriberCount = dto.SubscriberCount;
        channel.HiddenSubscriberCount = dto.HiddenSubscriberCount;
        channel.ViewCount = dto.ViewCount;
        channel.VideoCount = dto.VideoCount;
    }

    private void AddMetadataHistory(ChannelDto dto, CollectionRun run) =>
        db.ChannelMetadataHistories.Add(new ChannelMetadataHistory
        {
            ChannelId = dto.ChannelId,
            Metadata = dto.Metadata,
            RecordedDate = run.SnapshotDate,
            RunId = run.Id
        });

    private void AddStatusHistory(string channelId, CollectionStatus status, CollectionRun run) =>
        db.ChannelStatusHistories.Add(new ChannelStatusHistory
        {
            ChannelId = channelId,
            Status = status,
            RecordedDate = run.SnapshotDate,
            RunId = run.Id
        });
}
