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

    public async Task<ProcessResult> ProcessAsync(ChannelDto dto, DateOnly today, CancellationToken ct)
    {
        var existing = await FindChannelAsync(dto.ChannelId, ct);
        var isNew = false;
        var metadataChanged = false;

        if (existing is null)
        {
            isNew = true;
            var channel = new Channel
            {
                ChannelId = dto.ChannelId,
                Title = dto.Title,
                Description = dto.Description,
                CustomUrl = dto.CustomUrl,
                PublishedAt = dto.PublishedAt,
                SubscriberCount = dto.SubscriberCount,
                ViewCount = dto.ViewCount,
                VideoCount = dto.VideoCount,
                IsAvailable = true,
                IsTracked = true,
                UpdatedAt = DateTime.UtcNow
            };
            _db.Channels.Add(channel);
            _channels[channel.ChannelId] = channel;

            _db.ChannelMetadataHistories.Add(new ChannelMetadataHistory
            {
                ChannelId = dto.ChannelId,
                Title = dto.Title,
                Description = dto.Description,
                CustomUrl = dto.CustomUrl,
                PublishedAt = dto.PublishedAt,
                RecordedDate = today
            });

            _db.ChannelStatusHistories.Add(new ChannelStatusHistory
            {
                ChannelId = dto.ChannelId,
                Status = CollectionStatus.Available,
                RecordedDate = today
            });
        }
        else
        {
            var wasAvailable = existing.IsAvailable && existing.IsTracked;
            if (HasMetadataChanged(existing, dto))
            {
                metadataChanged = true;
                _db.ChannelMetadataHistories.Add(new ChannelMetadataHistory
                {
                    ChannelId = dto.ChannelId,
                    Title = dto.Title,
                    Description = dto.Description,
                    CustomUrl = dto.CustomUrl,
                    PublishedAt = dto.PublishedAt,
                    RecordedDate = today
                });

                existing.Title = dto.Title;
                existing.Description = dto.Description;
                existing.CustomUrl = dto.CustomUrl;
                existing.PublishedAt = dto.PublishedAt;
            }

            existing.SubscriberCount = dto.SubscriberCount;
            existing.ViewCount = dto.ViewCount;
            existing.VideoCount = dto.VideoCount;
            existing.IsAvailable = true;
            existing.IsTracked = true;
            existing.UpdatedAt = DateTime.UtcNow;

            if (!wasAvailable)
            {
                _db.ChannelStatusHistories.Add(new ChannelStatusHistory
                {
                    ChannelId = dto.ChannelId,
                    Status = CollectionStatus.Available,
                    RecordedDate = today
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
                VideoCount = dto.VideoCount
            };
            _db.ChannelStatsDailies.Add(stats);
            _stats[(stats.ChannelId, stats.SnapshotDate)] = stats;
        }
        else
        {
            existingStats.SubscriberCount = dto.SubscriberCount;
            existingStats.ViewCount = dto.ViewCount;
            existingStats.VideoCount = dto.VideoCount;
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

    internal static bool HasMetadataChanged(Channel existing, ChannelDto dto)
    {
        return existing.Title != dto.Title
            || existing.Description != dto.Description
            || existing.CustomUrl != dto.CustomUrl
            || existing.PublishedAt != dto.PublishedAt;
    }
}
