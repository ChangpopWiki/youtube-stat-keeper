using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.YouTube;

namespace YoutubeStatKeeper.Service.Workers.Collection;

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
    /// API가 반환한 대상을 추가하거나 갱신하고, 오늘자 통계 행을 씁니다.
    /// </summary>
    /// <param name="dtos">API가 반환한 대상.</param>
    /// <param name="run">이번 run.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>추가·메타데이터 변경 집계.</returns>
    public async Task<UpsertResult> UpsertAsync(IReadOnlyList<TDto> dtos, CollectionRun run, CancellationToken cancellationToken)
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

        return new UpsertResult(newCount, metadataChangeCount);
    }

    /// <summary>
    /// 대상들의 상태를 바꾸고, 실제로 바뀐 대상마다 상태 이력을 남깁니다.
    /// </summary>
    /// <param name="ids">상태를 바꿀 대상 ID.</param>
    /// <param name="status">바꿀 상태.</param>
    /// <param name="run">이번 run.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>상태가 바뀐 대상 수.</returns>
    public async Task<int> TransitionAsync(
        IReadOnlyCollection<string> ids, CollectionStatus status, CollectionRun run, CancellationToken cancellationToken)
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
    /// 추적 목록에 없는 대상을 모두 추적 제외로 바꿉니다.
    /// </summary>
    /// <param name="trackedIds">이번에 추적하는 대상 ID.</param>
    /// <param name="run">이번 run.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>추적 제외로 바뀐 대상 수.</returns>
    public async Task<int> UntrackAllExceptAsync(
        IReadOnlySet<string> trackedIds, CollectionRun run, CancellationToken cancellationToken)
    {
        // 아직 추적 제외가 아닌 대상을 후보로 읽습니다.
        string keyName = KeyName;
        List<string> candidateIds = await dbContext.Set<TEntity>()
            .Where(e => e.Status != CollectionStatus.Untracked)
            .Select(e => EF.Property<string>(e, keyName))
            .ToListAsync(cancellationToken);

        // 추적 목록에 없는 후보만 바꿉니다.
        List<string> untrackedIds = candidateIds.Where(id => trackedIds.Contains(id) is false).ToList();
        return await TransitionAsync(untrackedIds, CollectionStatus.Untracked, run, cancellationToken);
    }

    /// <summary>
    /// 같은 날 다시 수집했을 때, 이번 run이 쓰지 않은 오늘자 통계 행(추적 목록에서 빠졌거나 조회 실패한 대상)을 지웁니다.
    /// </summary>
    /// <param name="run">이번 run.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>지운 행 수.</returns>
    public Task<int> RemoveStaleStatsAsync(CollectionRun run, CancellationToken cancellationToken) =>
        dbContext.Set<TStats>()
            .Where(s => s.SnapshotDate == run.SnapshotDate && s.RunId != run.Id)
            .ExecuteDeleteAsync(cancellationToken);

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
    protected abstract void CopyStats(TEntity entity, TDto dto);

    /// <summary>
    /// ID·스냅숏 날짜·run만 채운 새 일일 통계 행을 만듭니다. 통계 값은 호출한 쪽이 채웁니다.
    /// </summary>
    /// <param name="dto">통계를 기록할 대상.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>새 일일 통계 행.</returns>
    protected abstract TStats NewStats(TDto dto, CollectionRun run);

    /// <summary>
    /// API가 반환한 통계를 일일 통계 행에 옮깁니다.
    /// </summary>
    /// <param name="stats">대상 일일 통계 행.</param>
    /// <param name="dto">API가 반환한 대상.</param>
    protected abstract void CopyStats(TStats stats, TDto dto);

    /// <summary>
    /// 대상의 메타데이터 이력 행을 만듭니다.
    /// </summary>
    /// <param name="dto">기록할 대상.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>새 메타데이터 이력 행.</returns>
    protected abstract object NewMetadataHistory(TDto dto, CollectionRun run);

    /// <summary>
    /// 대상의 상태 이력 행을 만듭니다.
    /// </summary>
    /// <param name="id">대상 ID.</param>
    /// <param name="status">바뀐 뒤의 상태.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>새 상태 이력 행.</returns>
    protected abstract object NewStatusHistory(string id, CollectionStatus status, CollectionRun run);

    /// <summary>
    /// 반영할 대상의 기존 행과 오늘자 통계 행을 묶음별로 읽습니다.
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

        // IN 절이 너무 길어지지 않게 묶음별로 읽습니다.
        foreach (TDto[] chunk in dtos.Chunk(DbBatch.Size))
        {
            // 이 묶음의 ID를 모읍니다.
            List<string> ids = chunk.Select(d => d.Id).ToList();

            // 기존 현재 상태 행을 읽어 담습니다.
            foreach (TEntity entity in await dbContext.Set<TEntity>()
                         .Where(e => ids.Contains(EF.Property<string>(e, keyName)))
                         .ToListAsync(cancellationToken))
                entities[entity.Id] = entity;

            // 오늘자 통계 행을 읽어 담습니다.
            foreach (TStats stats in await dbContext.Set<TStats>()
                         .Where(s => s.SnapshotDate == today && ids.Contains(EF.Property<string>(s, keyName)))
                         .ToListAsync(cancellationToken))
                todayStats[stats.TrackedId] = stats;
        }

        return (entities, todayStats);
    }

    /// <summary>
    /// 새 대상을 추가하고, 첫 메타데이터 이력과 Available 상태 이력을 남깁니다.
    /// </summary>
    /// <param name="dto">추가할 대상.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>추가한 현재 상태 행.</returns>
    private TEntity Add(TDto dto, CollectionRun run)
    {
        // 현재 상태 행을 추가합니다.
        TEntity entity = NewEntity(dto);
        entity.Status = CollectionStatus.Available;
        entity.UpdatedAt = time.UtcNow;
        CopyStats(entity, dto);
        dbContext.Add(entity);

        // 첫 이력을 남깁니다.
        dbContext.Add(NewMetadataHistory(dto, run));
        dbContext.Add(NewStatusHistory(dto.Id, CollectionStatus.Available, run));
        return entity;
    }

    /// <summary>
    /// 기존 대상을 갱신합니다. 메타데이터가 바뀌었으면 이력을 남기고, 상태는 Available로 되돌립니다.
    /// </summary>
    /// <param name="entity">기존 현재 상태 행.</param>
    /// <param name="dto">API가 반환한 대상.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>메타데이터가 바뀌었으면 true, 아니면 false.</returns>
    private bool Update(TEntity entity, TDto dto, CollectionRun run)
    {
        // 메타데이터가 바뀌었으면 바꾸고 이력을 남깁니다.
        bool metadataChanged = entity.Metadata.Equals(dto.Metadata) is false;
        if (metadataChanged)
        {
            entity.Metadata = dto.Metadata;
            dbContext.Add(NewMetadataHistory(dto, run));
        }

        // 통계와 상태를 갱신합니다.
        CopyStats(entity, dto);
        entity.UpdatedAt = time.UtcNow;
        SetStatus(entity, CollectionStatus.Available, run);
        return metadataChanged;
    }

    /// <summary>
    /// 대상의 상태를 바꾸고 상태 이력을 남깁니다.
    /// </summary>
    /// <param name="entity">대상 현재 상태 행.</param>
    /// <param name="status">바꿀 상태.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>상태가 바뀌었으면 true, 이미 같은 상태였으면 false.</returns>
    private bool SetStatus(TEntity entity, CollectionStatus status, CollectionRun run)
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
    private void UpsertStats(Dictionary<string, TStats> todayStats, TDto dto, CollectionRun run)
    {
        // 오늘자 행이 없으면 만듭니다.
        if (todayStats.TryGetValue(dto.Id, out TStats? stats) is false)
        {
            stats = NewStats(dto, run);
            dbContext.Add(stats);
            todayStats[dto.Id] = stats;
        }

        // 통계를 쓰고 이번 run이 쓴 행으로 표시합니다.
        CopyStats(stats, dto);
        stats.RunId = run.Id;
    }
}
