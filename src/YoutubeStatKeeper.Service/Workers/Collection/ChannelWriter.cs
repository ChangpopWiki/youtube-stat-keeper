using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.YouTube;

namespace YoutubeStatKeeper.Service.Workers.Collection;

/// <summary>
/// 채널 쪽 DB 쓰기를 모두 맡는 기록기입니다.
/// 상태가 바뀔 때마다 상태 이력을, 메타데이터가 바뀔 때마다 메타데이터 이력을 남깁니다.
/// </summary>
/// <param name="dbContext">쓰기를 모을 DB 컨텍스트. 저장은 호출자가 합니다.</param>
/// <param name="time">갱신 시각에 쓰는 시계.</param>
public class ChannelWriter(AppDbContext dbContext, TimeProvider time)
{
    /// <summary>
    /// API가 반환한 채널을 추가하거나 갱신하고, 오늘자 통계 행을 씁니다.
    /// </summary>
    /// <param name="dtos">API가 반환한 채널.</param>
    /// <param name="run">이번 run.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>추가·메타데이터 변경 집계.</returns>
    public async Task<UpsertResult> UpsertAsync(IReadOnlyList<ChannelDto> dtos, CollectionRun run, CancellationToken cancellationToken)
    {
        // 기존 채널과 오늘자 통계를 한꺼번에 읽어 둡니다.
        var (channels, todayStats) = await LoadExistingAsync(dtos, run.SnapshotDate, cancellationToken);
        int newCount = 0;
        int metadataChangeCount = 0;

        // 채널마다 반영합니다.
        foreach (ChannelDto dto in dtos)
        {
            // 이미 있는 채널인가요?
            if (channels.TryGetValue(dto.ChannelId, out Channel? channel))
            {
                // 예 - 갱신하고 메타데이터 변경을 셉니다.
                if (Update(channel, dto, run))
                    metadataChangeCount++;
            }
            else
            {
                // 아니요 - 새로 추가합니다.
                channels[dto.ChannelId] = Add(dto, run);
                newCount++;
            }

            UpsertStats(todayStats, dto, run);
        }

        return new UpsertResult(newCount, metadataChangeCount);
    }

    /// <summary>
    /// 채널들의 상태를 바꾸고, 실제로 바뀐 채널마다 상태 이력을 남깁니다.
    /// </summary>
    /// <param name="channelIds">상태를 바꿀 채널 ID.</param>
    /// <param name="status">바꿀 상태.</param>
    /// <param name="run">이번 run.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>상태가 바뀐 채널 수.</returns>
    public async Task<int> TransitionAsync(
        IReadOnlyCollection<string> channelIds, CollectionStatus status, CollectionRun run, CancellationToken cancellationToken)
    {
        // 상태가 다른 채널만 묶음별로 읽어 바꿉니다.
        int transitions = 0;
        foreach (string[] chunk in channelIds.Chunk(DbBatch.Size))
        {
            List<Channel> channels = await dbContext.Channels
                .Where(c => chunk.Contains(c.ChannelId) && c.Status != status)
                .ToListAsync(cancellationToken);
            foreach (Channel channel in channels)
            {
                if (SetStatus(channel, status, run))
                    transitions++;
            }
        }

        return transitions;
    }

    /// <summary>
    /// 추적 목록에 없는 채널을 모두 추적 제외로 바꿉니다.
    /// </summary>
    /// <param name="trackedIds">이번에 추적하는 채널 ID.</param>
    /// <param name="run">이번 run.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>추적 제외로 바뀐 채널 수.</returns>
    public async Task<int> UntrackAllExceptAsync(IReadOnlySet<string> trackedIds, CollectionRun run, CancellationToken cancellationToken)
    {
        // 아직 추적 제외가 아닌 채널을 후보로 읽습니다.
        List<string> candidateIds = await dbContext.Channels
            .Where(c => c.Status != CollectionStatus.Untracked)
            .Select(c => c.ChannelId)
            .ToListAsync(cancellationToken);

        // 추적 목록에 없는 후보만 바꿉니다.
        return await TransitionAsync(
            candidateIds.Where(id => !trackedIds.Contains(id)).ToList(), CollectionStatus.Untracked, run, cancellationToken);
    }

    /// <summary>
    /// 같은 날 다시 수집했을 때, 이번 run이 쓰지 않은 오늘자 행(더 이상 참조되지 않거나 조회 실패한 항목)을 지웁니다.
    /// </summary>
    /// <param name="run">이번 run.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>지운 행 수.</returns>
    public Task<int> RemoveStaleStatsAsync(CollectionRun run, CancellationToken cancellationToken) =>
        dbContext.ChannelStatsDailies
            .Where(s => s.SnapshotDate == run.SnapshotDate && s.RunId != run.Id)
            .ExecuteDeleteAsync(cancellationToken);

    /// <summary>
    /// 반영할 채널의 기존 행과 오늘자 통계 행을 묶음별로 읽습니다.
    /// </summary>
    /// <param name="dtos">반영할 채널.</param>
    /// <param name="today">오늘 스냅숏 날짜(KST).</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>채널 ID별 기존 채널과 오늘자 통계.</returns>
    private async Task<(Dictionary<string, Channel> Channels, Dictionary<string, ChannelStatsDaily> TodayStats)> LoadExistingAsync(
        IReadOnlyList<ChannelDto> dtos, DateOnly today, CancellationToken cancellationToken)
    {
        var channels = new Dictionary<string, Channel>();
        var todayStats = new Dictionary<string, ChannelStatsDaily>();

        // IN 절이 너무 길어지지 않게 묶음별로 읽습니다.
        foreach (ChannelDto[] chunk in dtos.Chunk(DbBatch.Size))
        {
            var ids = chunk.Select(d => d.ChannelId).ToList();

            foreach (Channel channel in await dbContext.Channels.Where(c => ids.Contains(c.ChannelId)).ToListAsync(cancellationToken))
                channels[channel.ChannelId] = channel;

            foreach (ChannelStatsDaily stats in await dbContext.ChannelStatsDailies
                         .Where(s => s.SnapshotDate == today && ids.Contains(s.ChannelId))
                         .ToListAsync(cancellationToken))
                todayStats[stats.ChannelId] = stats;
        }

        return (channels, todayStats);
    }

    /// <summary>
    /// 새 채널을 추가하고, 첫 메타데이터 이력과 Available 상태 이력을 남깁니다.
    /// </summary>
    /// <param name="dto">추가할 채널.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>추가한 채널.</returns>
    private Channel Add(ChannelDto dto, CollectionRun run)
    {
        // 채널 행을 추가합니다.
        var channel = new Channel
        {
            ChannelId = dto.ChannelId,
            Metadata = dto.Metadata,
            Status = CollectionStatus.Available,
            UpdatedAt = time.UtcNow
        };
        ApplyStats(channel, dto);
        dbContext.Channels.Add(channel);

        // 첫 이력을 남깁니다.
        AddMetadataHistory(dto, run);
        AddStatusHistory(dto.ChannelId, CollectionStatus.Available, run);
        return channel;
    }

    /// <summary>
    /// 기존 채널을 갱신합니다. 메타데이터가 바뀌었으면 이력을 남기고, 상태는 Available로 되돌립니다.
    /// </summary>
    /// <param name="channel">기존 채널.</param>
    /// <param name="dto">API가 반환한 채널.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>메타데이터가 바뀌었으면 true, 아니면 false.</returns>
    private bool Update(Channel channel, ChannelDto dto, CollectionRun run)
    {
        // 메타데이터가 바뀌었으면 바꾸고 이력을 남깁니다.
        bool metadataChanged = channel.Metadata != dto.Metadata;
        if (metadataChanged)
        {
            channel.Metadata = dto.Metadata;
            AddMetadataHistory(dto, run);
        }

        // 통계와 상태를 갱신합니다.
        ApplyStats(channel, dto);
        channel.UpdatedAt = time.UtcNow;
        SetStatus(channel, CollectionStatus.Available, run);
        return metadataChanged;
    }

    /// <summary>
    /// 채널의 상태를 바꾸고 상태 이력을 남깁니다.
    /// </summary>
    /// <param name="channel">대상 채널.</param>
    /// <param name="status">바꿀 상태.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>상태가 바뀌었으면 true, 이미 같은 상태였으면 false.</returns>
    private bool SetStatus(Channel channel, CollectionStatus status, CollectionRun run)
    {
        // 이미 같은 상태면 이력을 남기지 않습니다.
        if (channel.Status == status)
            return false;

        // 상태를 바꾸고 이력을 남깁니다.
        channel.Status = status;
        channel.UpdatedAt = time.UtcNow;
        AddStatusHistory(channel.ChannelId, status, run);
        return true;
    }

    /// <summary>
    /// 채널의 오늘자 통계 행을 쓰고, 이번 run이 쓴 행으로 표시합니다.
    /// </summary>
    /// <param name="todayStats">채널 ID별 오늘자 통계. 새로 만든 행을 더합니다.</param>
    /// <param name="dto">API가 반환한 채널.</param>
    /// <param name="run">이번 run.</param>
    private void UpsertStats(Dictionary<string, ChannelStatsDaily> todayStats, ChannelDto dto, CollectionRun run)
    {
        // 오늘자 행이 없으면 만듭니다.
        if (todayStats.TryGetValue(dto.ChannelId, out ChannelStatsDaily? stats) is false)
        {
            stats = new ChannelStatsDaily { ChannelId = dto.ChannelId, SnapshotDate = run.SnapshotDate, RunId = run.Id };
            dbContext.ChannelStatsDailies.Add(stats);
            todayStats[dto.ChannelId] = stats;
        }

        // 통계를 씁니다.
        stats.SubscriberCount = dto.SubscriberCount;
        stats.ViewCount = dto.ViewCount;
        stats.VideoCount = dto.VideoCount;
        stats.RunId = run.Id;
    }

    /// <summary>
    /// API가 반환한 통계를 채널 행에 옮깁니다.
    /// </summary>
    /// <param name="channel">대상 채널.</param>
    /// <param name="dto">API가 반환한 채널.</param>
    private static void ApplyStats(Channel channel, ChannelDto dto)
    {
        channel.SubscriberCount = dto.SubscriberCount;
        channel.HiddenSubscriberCount = dto.HiddenSubscriberCount;
        channel.ViewCount = dto.ViewCount;
        channel.VideoCount = dto.VideoCount;
    }

    /// <summary>
    /// 채널 메타데이터 이력을 남깁니다.
    /// </summary>
    /// <param name="dto">기록할 채널.</param>
    /// <param name="run">이번 run.</param>
    private void AddMetadataHistory(ChannelDto dto, CollectionRun run) =>
        dbContext.ChannelMetadataHistories.Add(new ChannelMetadataHistory
        {
            ChannelId = dto.ChannelId,
            Metadata = dto.Metadata,
            RecordedDate = run.SnapshotDate,
            RunId = run.Id
        });

    /// <summary>
    /// 채널 상태 이력을 남깁니다.
    /// </summary>
    /// <param name="channelId">대상 채널 ID.</param>
    /// <param name="status">바뀐 뒤의 상태.</param>
    /// <param name="run">이번 run.</param>
    private void AddStatusHistory(string channelId, CollectionStatus status, CollectionRun run) =>
        dbContext.ChannelStatusHistories.Add(new ChannelStatusHistory
        {
            ChannelId = channelId,
            Status = status,
            RecordedDate = run.SnapshotDate,
            RunId = run.Id
        });
}
