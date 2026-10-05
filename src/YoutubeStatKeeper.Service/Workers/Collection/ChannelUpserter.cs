using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.YouTube;

namespace YoutubeStatKeeper.Service.Workers.Collection;

public class ChannelUpserter
{
    private readonly AppDbContext _db;
    private readonly Dictionary<string, Channel> _channels = new();
    private readonly Dictionary<(string ChannelId, DateOnly SnapshotDate), ChannelStatsDaily> _stats = new();

    // PrefetchAsync 이후에는 딕셔너리에 없음 = DB에 없음으로 간주한다.
    private bool _prefetched;

    public ChannelUpserter(AppDbContext db)
    {
        _db = db;
    }

    public async Task PrefetchAsync(IReadOnlyList<ChannelDto> channels, DateOnly today, CancellationToken ct)
    {
        _prefetched = true;
        if (channels.Count == 0)
            return;

        var ids = channels.Select(c => c.ChannelId).ToList();

        foreach (var channel in await _db.Channels.Where(c => ids.Contains(c.ChannelId)).ToListAsync(ct))
            _channels[channel.ChannelId] = channel;

        foreach (var stats in await _db.ChannelStatsDailies
                     .Where(s => s.SnapshotDate == today && ids.Contains(s.ChannelId))
                     .ToListAsync(ct))
            _stats[(stats.ChannelId, stats.SnapshotDate)] = stats;
    }

    public async Task<ProcessResult> ProcessAsync(ChannelDto dto, DateOnly today, int runId, CancellationToken ct)
    {
        var existing = await FindChannelAsync(dto.ChannelId, ct);
        var isNew = false;
        var metadataChanged = false;

        if (existing is null)
        {
            isNew = true;
            var channel = new Channel { ChannelId = dto.ChannelId };
            ApplyMetadata(channel, dto);
            ApplyStats(channel, dto);
            channel.Status = CollectionStatus.Available;
            channel.UpdatedAt = DateTime.UtcNow;
            _db.Channels.Add(channel);
            _channels[channel.ChannelId] = channel;

            _db.ChannelMetadataHistories.Add(CreateMetadataSnapshot(dto, today, runId));
            _db.ChannelStatusHistories.Add(new ChannelStatusHistory
            {
                ChannelId = dto.ChannelId,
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
                _db.ChannelMetadataHistories.Add(CreateMetadataSnapshot(dto, today, runId));
                ApplyMetadata(existing, dto);
            }

            ApplyStats(existing, dto);
            existing.UpdatedAt = DateTime.UtcNow;

            if (existing.Status != CollectionStatus.Available)
            {
                existing.Status = CollectionStatus.Available;
                _db.ChannelStatusHistories.Add(new ChannelStatusHistory
                {
                    ChannelId = dto.ChannelId,
                    Status = CollectionStatus.Available,
                    RecordedDate = today,
                    RunId = runId
                });
            }
        }

        // Upsert daily stats
        var existingStats = await FindStatsAsync(dto.ChannelId, today, ct);
        if (existingStats is null)
        {
            var stats = new ChannelStatsDaily
            {
                ChannelId = dto.ChannelId,
                SnapshotDate = today,
                SubscriberCount = dto.SubscriberCount,
                ViewCount = dto.ViewCount,
                VideoCount = dto.VideoCount,
                RunId = runId
            };
            _db.ChannelStatsDailies.Add(stats);
            _stats[(stats.ChannelId, stats.SnapshotDate)] = stats;
        }
        else
        {
            existingStats.SubscriberCount = dto.SubscriberCount;
            existingStats.ViewCount = dto.ViewCount;
            existingStats.VideoCount = dto.VideoCount;
            existingStats.RunId = runId;
        }

        return new ProcessResult(isNew, metadataChanged);
    }

    private async Task<Channel?> FindChannelAsync(string channelId, CancellationToken ct)
    {
        if (_prefetched)
            return _channels.GetValueOrDefault(channelId);

        return await _db.Channels.FindAsync([channelId], ct);
    }

    private async Task<ChannelStatsDaily?> FindStatsAsync(string channelId, DateOnly today, CancellationToken ct)
    {
        if (_prefetched)
            return _stats.GetValueOrDefault((channelId, today));

        return await _db.ChannelStatsDailies.FindAsync([channelId, today], ct);
    }

    private static void ApplyMetadata(Channel channel, ChannelDto dto)
    {
        channel.Title = dto.Title;
        channel.Description = dto.Description;
        channel.CustomUrl = dto.CustomUrl;
        channel.PublishedAt = dto.PublishedAt;
    }

    private static void ApplyStats(Channel channel, ChannelDto dto)
    {
        channel.SubscriberCount = dto.SubscriberCount;
        channel.HiddenSubscriberCount = dto.HiddenSubscriberCount;
        channel.ViewCount = dto.ViewCount;
        channel.VideoCount = dto.VideoCount;
    }

    private static ChannelMetadataHistory CreateMetadataSnapshot(ChannelDto dto, DateOnly today, int runId) => new()
    {
        ChannelId = dto.ChannelId,
        Title = dto.Title,
        Description = dto.Description,
        CustomUrl = dto.CustomUrl,
        PublishedAt = dto.PublishedAt,
        RecordedDate = today,
        RunId = runId
    };

    internal static bool HasMetadataChanged(Channel existing, ChannelDto dto)
    {
        return existing.Title != dto.Title
            || existing.Description != dto.Description
            || existing.CustomUrl != dto.CustomUrl
            || existing.PublishedAt != dto.PublishedAt;
    }
}
