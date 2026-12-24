using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Service.Data;
using YoutubeStatKeeper.Service.Models;
using YoutubeStatKeeper.Service.YouTube;

namespace YoutubeStatKeeper.Service.Pipeline;

/// <summary>
/// 추적 대상 한 종류(영상 또는 채널)의 DB 쓰기를 모두 맡는 기록기의 공통 바탕입니다.
/// 상태가 바뀔 때마다 상태 이력을, 메타데이터가 바뀔 때마다 메타데이터 이력을, run마다 통계 이력을 남기는 규칙을
/// 여기 한 곳에 두고, 종류마다 다른 필드 매핑만 파생 클래스가 채웁니다.
/// </summary>
/// <typeparam name="TEntity">대상의 현재 상태 행.</typeparam>
/// <typeparam name="TDto">API가 반환한 대상 데이터.</typeparam>
/// <typeparam name="TMetadata">대상의 메타데이터. 값으로 비교해 변경 여부를 판단합니다.</typeparam>
/// <param name="dbContext">쓰기를 모을 DB 컨텍스트. 저장은 호출자가 합니다.</param>
/// <param name="time">갱신 시각에 쓰는 시계.</param>
public abstract class TrackedWriter<TEntity, TDto, TMetadata>(AppDbContext dbContext, TimeProvider time)
    where TEntity : class, ITrackedEntity<TMetadata>
    where TDto : IYouTubeResource<TMetadata>
    where TMetadata : notnull, IEquatable<TMetadata>
{
    /// <summary>
    /// 현재 상태 행의 ID 속성 이름을 가져옵니다.
    /// 종류마다 ID 속성 이름이 달라, DB 쿼리에서는 이 이름으로 속성을 가리킵니다.
    /// </summary>
    protected abstract string KeyName { get; }

    /// <summary>
    /// API가 반환한 대상을 추가하거나 갱신하고, 대상마다 이번 run의 통계 이력을 남깁니다.
    /// 추적 상태는 바꾸지 않습니다(새 대상만 Available로 추가합니다). 상태는 <see cref="ApplyStatusesAsync"/>가 정합니다.
    /// </summary>
    /// <param name="dtos">API가 반환한 대상.</param>
    /// <param name="run">이번 run.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>추가·메타데이터 변경 집계.</returns>
    public async Task<UpsertResult> UpsertAsync(IReadOnlyList<TDto> dtos, Run run, CancellationToken cancellationToken)
    {
        // 기존 행을 한꺼번에 읽어 둡니다.
        Dictionary<string, TEntity> entities = await LoadExistingAsync(dtos, cancellationToken);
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

            // 이번 run의 통계 이력을 남깁니다.
            dbContext.Add(NewStatsHistory(dto, run));
        }

        return new UpsertResult(newCount, metadataChangeCount);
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
    /// API가 반환한 통계와, 메타데이터가 아니어서 최신 값만 두는 값을 현재 상태 행에 옮깁니다.
    /// </summary>
    /// <param name="entity">대상 현재 상태 행.</param>
    /// <param name="dto">API가 반환한 대상.</param>
    protected abstract void CopyCurrentStats(TEntity entity, TDto dto);

    /// <summary>
    /// 대상의 통계 이력 행을 만듭니다.
    /// </summary>
    /// <param name="dto">통계를 기록할 대상.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>새 통계 이력 행.</returns>
    protected abstract object NewStatsHistory(TDto dto, Run run);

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
    /// 반영할 대상의 기존 행을 묶음별로 읽습니다.
    /// </summary>
    /// <param name="dtos">반영할 대상.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>대상 ID별 기존 행.</returns>
    private async Task<Dictionary<string, TEntity>> LoadExistingAsync(
        IReadOnlyList<TDto> dtos, CancellationToken cancellationToken)
    {
        // 쿼리에 쓸 ID 속성 이름과, 읽은 행을 ID별로 담을 사전을 준비합니다.
        string keyName = KeyName;
        var entities = new Dictionary<string, TEntity>();

        // 기존 현재 상태 행을 IN 절이 너무 길어지지 않게 묶음별로 읽어 담습니다.
        foreach (TDto[] chunk in dtos.Chunk(DbBatch.Size))
        {
            List<string> ids = chunk.Select(d => d.Id).ToList();
            foreach (TEntity entity in await dbContext.Set<TEntity>()
                         .Where(e => ids.Contains(EF.Property<string>(e, keyName)))
                         .ToListAsync(cancellationToken))
                entities[entity.Id] = entity;
        }

        return entities;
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
}
