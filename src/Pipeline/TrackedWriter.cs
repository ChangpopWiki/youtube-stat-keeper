using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Service.Data;
using YoutubeStatKeeper.Service.Models;
using YoutubeStatKeeper.Service.YouTube;

namespace YoutubeStatKeeper.Service.Pipeline;

/// <summary>
/// 추적 대상 한 종류(영상 또는 채널)의 DB 쓰기를 모두 맡는 기록기의 공통 바탕입니다.
/// 상태가 바뀔 때마다 상태 이력을, 메타데이터가 바뀔 때마다 메타데이터 이력을 남기는 규칙을 여기 한 곳에 두고,
/// 종류마다 다른 필드 매핑만 파생 클래스가 채웁니다.
/// </summary>
/// <typeparam name="TEntity">대상의 현재 상태 행.</typeparam>
/// <typeparam name="TStats">대상의 일일 통계 행.</typeparam>
/// <typeparam name="TDto">API가 반환한 대상 데이터.</typeparam>
/// <typeparam name="TMetadata">대상의 메타데이터. 값으로 비교해 변경 여부를 판단합니다.</typeparam>
/// <param name="dbContext">쓰기를 모을 DB 컨텍스트. 저장은 호출자가 합니다.</param>
/// <param name="time">갱신 시각에 쓰는 시계.</param>
public abstract class TrackedWriter<TEntity, TStats, TDto, TMetadata>(AppDbContext dbContext, TimeProvider time)
    where TEntity : class, ITrackedEntity<TMetadata>
    where TStats : class, IDailyStats
    where TDto : IYouTubeResource<TMetadata>
    where TMetadata : notnull, IEquatable<TMetadata>
{
    /// <summary>
    /// 현재 상태 행과 일일 통계 행이 함께 쓰는 ID 속성의 이름을 가져옵니다.
    /// 종류마다 ID 속성 이름이 달라, DB 쿼리에서는 이 이름으로 속성을 가리킵니다.
    /// </summary>
    protected abstract string KeyName { get; }

    /// <summary>
    /// API가 반환한 대상을 추가하거나 갱신하고, 오늘자 통계를 이번에 반환된 대상의 것만 남게 맞춥니다.
    /// 추적 상태는 바꾸지 않습니다(새 대상만 Available로 추가합니다). 상태는 <see cref="ApplyStatusesAsync"/>가 정합니다.
    /// </summary>
    /// <param name="dtos">API가 반환한 대상.</param>
    /// <param name="run">이번 run.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>추가·메타데이터 변경·오늘자 통계 제거 집계.</returns>
    public async Task<UpsertResult> UpsertAsync(IReadOnlyList<TDto> dtos, Run run, CancellationToken cancellationToken)
    {
        // 기존 행과 오늘자 통계를 한꺼번에 읽어 둡니다.
        var (entities, todayStats) = await LoadExistingAsync(dtos, run.SnapshotDate, cancellationToken);
        int newCount = 0;
        int metadataChangeCount = 0;

        // 대상마다 반영합니다.
        foreach (TDto dto in dtos)
        {
            // 이미 있는 대상인가요?
            if (entities.TryGetValue(dto.Id, out TEntity? entity))
            {
                // 예 - 갱신하고 메타데이터 변경을 셉니다.
                if (Update(entity, dto, run))
                    metadataChangeCount++;
            }
            else
            {
                // 아니요 - 새로 추가합니다.
                entities[dto.Id] = Add(dto, run);
                newCount++;
            }

            // 오늘자 통계를 씁니다.
            UpsertStats(todayStats, dto, run);
        }

        // 이번에 반환되지 않은 대상의 오늘자 통계를 지웁니다(같은 날 다시 수집했을 때만 남아 있습니다).
        HashSet<string> returnedIds = dtos.Select(d => d.Id).ToHashSet();
        List<TStats> staleStats = todayStats.Values.Where(s => returnedIds.Contains(s.TrackedId) is false).ToList();
        dbContext.RemoveRange(staleStats);

        return new UpsertResult(newCount, metadataChangeCount, staleStats.Count);
    }

    /// <summary>
    /// 대상마다 정해진 추적 상태로 바꾸고, 정해지지 않은 대상은 모두 Untracked로 바꿉니다.
    /// 실제로 바뀐 대상마다 상태 이력을 남깁니다. 아직 DB에 없는 새 대상은 추가할 때 Available이 되므로 건드리지 않습니다.
    /// </summary>
    /// <param name="statusById">이번 수집에서 상태가 정해진 대상의 ID별 상태.</param>
    /// <param name="run">이번 run.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>Unavailable·Untracked로 바뀐 대상 수.</returns>
    public async Task<StatusChanges> ApplyStatusesAsync(
        IReadOnlyDictionary<string, TrackingStatus> statusById, Run run, CancellationToken cancellationToken)
    {
        // 상태가 정해진 대상을 상태별로 묶어 바꿉니다.
        var changed = new Dictionary<TrackingStatus, int>();
        foreach (IGrouping<TrackingStatus, string> group in statusById.GroupBy(p => p.Value, p => p.Key))
            changed[group.Key] = await TransitionAsync(group.ToList(), group.Key, run, cancellationToken);

        // 상태가 정해지지 않았는데 아직 추적 제외가 아닌 대상을 찾습니다.
        string keyName = KeyName;
        List<string> trackedIds = await dbContext.Set<TEntity>()
            .Where(e => e.Status != TrackingStatus.Untracked)
            .Select(e => EF.Property<string>(e, keyName))
            .ToListAsync(cancellationToken);
        List<string> untrackedIds = trackedIds.Where(id => statusById.ContainsKey(id) is false).ToList();

        // 그 대상을 추적 제외로 바꿉니다.
        int untracked = await TransitionAsync(untrackedIds, TrackingStatus.Untracked, run, cancellationToken);
        return new StatusChanges(changed.GetValueOrDefault(TrackingStatus.Unavailable), untracked);
    }

    /// <summary>
    /// ID와 메타데이터만 채운 새 현재 상태 행을 만듭니다. 통계·상태·갱신 시각은 호출한 쪽이 채웁니다.
    /// </summary>
    /// <param name="dto">추가할 대상.</param>
    /// <returns>새 현재 상태 행.</returns>
    protected abstract TEntity NewEntity(TDto dto);

    /// <summary>
    /// API가 반환한 통계를 현재 상태 행에 옮깁니다.
    /// </summary>
    /// <param name="entity">대상 현재 상태 행.</param>
    /// <param name="dto">API가 반환한 대상.</param>
    protected abstract void CopyCurrentStats(TEntity entity, TDto dto);

    /// <summary>
    /// ID·스냅숏 날짜·run만 채운 새 일일 통계 행을 만듭니다. 통계 값은 호출한 쪽이 채웁니다.
    /// </summary>
    /// <param name="dto">통계를 기록할 대상.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>새 일일 통계 행.</returns>
    protected abstract TStats NewStats(TDto dto, Run run);

    /// <summary>
    /// API가 반환한 통계를 일일 통계 행에 옮깁니다.
    /// </summary>
    /// <param name="stats">대상 일일 통계 행.</param>
    /// <param name="dto">API가 반환한 대상.</param>
    protected abstract void CopyDailyStats(TStats stats, TDto dto);

    /// <summary>
    /// 대상의 메타데이터 이력 행을 만듭니다.
    /// </summary>
    /// <param name="dto">기록할 대상.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>새 메타데이터 이력 행.</returns>
    protected abstract object NewMetadataHistory(TDto dto, Run run);

    /// <summary>
    /// 대상의 상태 이력 행을 만듭니다.
    /// </summary>
    /// <param name="id">대상 ID.</param>
    /// <param name="status">바뀐 뒤의 상태.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>새 상태 이력 행.</returns>
    protected abstract object NewStatusHistory(string id, TrackingStatus status, Run run);

    /// <summary>
    /// 대상들의 상태를 바꾸고, 실제로 바뀐 대상마다 상태 이력을 남깁니다.
    /// </summary>
    /// <param name="ids">상태를 바꿀 대상 ID.</param>
    /// <param name="status">바꿀 상태.</param>
    /// <param name="run">이번 run.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>상태가 바뀐 대상 수.</returns>
    private async Task<int> TransitionAsync(
        IReadOnlyCollection<string> ids, TrackingStatus status, Run run, CancellationToken cancellationToken)
    {
        // 상태가 다른 대상만 묶음별로 읽어 바꿉니다.
        string keyName = KeyName;
        int transitions = 0;
        foreach (string[] chunk in ids.Chunk(DbBatch.Size))
        {
            List<TEntity> entities = await dbContext.Set<TEntity>()
                .Where(e => chunk.Contains(EF.Property<string>(e, keyName)) && e.Status != status)
                .ToListAsync(cancellationToken);
            foreach (TEntity entity in entities)
            {
                if (SetStatus(entity, status, run))
                    transitions++;
            }
        }

        return transitions;
    }

    /// <summary>
    /// 반영할 대상의 기존 행을 묶음별로 읽고, 이 종류의 오늘자 통계 행을 모두 읽습니다.
    /// </summary>
    /// <param name="dtos">반영할 대상.</param>
    /// <param name="today">오늘 스냅숏 날짜(KST).</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>대상 ID별 기존 행과 오늘자 통계.</returns>
    private async Task<(Dictionary<string, TEntity> Entities, Dictionary<string, TStats> TodayStats)> LoadExistingAsync(
        IReadOnlyList<TDto> dtos, DateOnly today, CancellationToken cancellationToken)
    {
        // 쿼리에 쓸 ID 속성 이름과, 읽은 행을 ID별로 담을 사전을 준비합니다.
        string keyName = KeyName;
        var entities = new Dictionary<string, TEntity>();
        var todayStats = new Dictionary<string, TStats>();

        // 기존 현재 상태 행을 IN 절이 너무 길어지지 않게 묶음별로 읽어 담습니다.
        foreach (TDto[] chunk in dtos.Chunk(DbBatch.Size))
        {
            List<string> ids = chunk.Select(d => d.Id).ToList();
            foreach (TEntity entity in await dbContext.Set<TEntity>()
                         .Where(e => ids.Contains(EF.Property<string>(e, keyName)))
                         .ToListAsync(cancellationToken))
                entities[entity.Id] = entity;
        }

        // 오늘자 통계 행은 이번에 반환되지 않은 대상의 것까지 모두 읽어 담습니다(남길지 지울지 정해야 하므로).
        foreach (TStats stats in await dbContext.Set<TStats>()
                     .Where(s => s.SnapshotDate == today)
                     .ToListAsync(cancellationToken))
            todayStats[stats.TrackedId] = stats;

        return (entities, todayStats);
    }

    /// <summary>
    /// 새 대상을 추가하고, 첫 메타데이터 이력과 Available 상태 이력을 남깁니다.
    /// </summary>
    /// <param name="dto">추가할 대상.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>추가한 현재 상태 행.</returns>
    private TEntity Add(TDto dto, Run run)
    {
        // 현재 상태 행을 추가합니다.
        TEntity entity = NewEntity(dto);
        entity.Status = TrackingStatus.Available;
        entity.UpdatedAt = time.UtcNow;
        CopyCurrentStats(entity, dto);
        dbContext.Add(entity);

        // 첫 이력을 남깁니다.
        dbContext.Add(NewMetadataHistory(dto, run));
        dbContext.Add(NewStatusHistory(dto.Id, TrackingStatus.Available, run));
        return entity;
    }

    /// <summary>
    /// 기존 대상을 갱신합니다. 메타데이터가 바뀌었으면 이력을 남깁니다.
    /// </summary>
    /// <param name="entity">기존 현재 상태 행.</param>
    /// <param name="dto">API가 반환한 대상.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>메타데이터가 바뀌었으면 true, 아니면 false.</returns>
    private bool Update(TEntity entity, TDto dto, Run run)
    {
        // 메타데이터가 바뀌었으면 바꾸고 이력을 남깁니다.
        bool metadataChanged = entity.Metadata.Equals(dto.Metadata) is false;
        if (metadataChanged)
        {
            entity.Metadata = dto.Metadata;
            dbContext.Add(NewMetadataHistory(dto, run));
        }

        // 통계를 갱신합니다.
        CopyCurrentStats(entity, dto);
        entity.UpdatedAt = time.UtcNow;
        return metadataChanged;
    }

    /// <summary>
    /// 대상의 상태를 바꾸고 상태 이력을 남깁니다.
    /// </summary>
    /// <param name="entity">대상 현재 상태 행.</param>
    /// <param name="status">바꿀 상태.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>상태가 바뀌었으면 true, 이미 같은 상태였으면 false.</returns>
    private bool SetStatus(TEntity entity, TrackingStatus status, Run run)
    {
        // 이미 같은 상태면 이력을 남기지 않습니다.
        if (entity.Status == status)
            return false;

        // 상태를 바꾸고 이력을 남깁니다.
        entity.Status = status;
        entity.UpdatedAt = time.UtcNow;
        dbContext.Add(NewStatusHistory(entity.Id, status, run));
        return true;
    }

    /// <summary>
    /// 대상의 오늘자 통계 행을 쓰고, 이번 run이 쓴 행으로 표시합니다.
    /// </summary>
    /// <param name="todayStats">대상 ID별 오늘자 통계. 새로 만든 행을 더합니다.</param>
    /// <param name="dto">API가 반환한 대상.</param>
    /// <param name="run">이번 run.</param>
    private void UpsertStats(Dictionary<string, TStats> todayStats, TDto dto, Run run)
    {
        // 오늘자 행이 없으면 만듭니다.
        if (todayStats.TryGetValue(dto.Id, out TStats? stats) is false)
        {
            stats = NewStats(dto, run);
            dbContext.Add(stats);
            todayStats[dto.Id] = stats;
        }

        // 통계를 쓰고 이번 run이 쓴 행으로 표시합니다.
        CopyDailyStats(stats, dto);
        stats.RunId = run.Id;
    }
}
