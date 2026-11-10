using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.YouTube;

namespace YoutubeStatKeeper.Service.Workers.Collection;

/// <summary>
/// 채널 쪽 DB 쓰기를 모두 맡는 기록기입니다.
/// 반영 규칙은 <see cref="TrackedWriter{TEntity, TStats, TDto, TMetadata}"/>에 있고, 여기에는 채널의 필드 매핑만 둡니다.
/// </summary>
/// <param name="dbContext">쓰기를 모을 DB 컨텍스트. 저장은 호출자가 합니다.</param>
/// <param name="time">갱신 시각에 쓰는 시계.</param>
public class ChannelWriter(AppDbContext dbContext, TimeProvider time)
    : TrackedWriter<Channel, ChannelStatsDaily, ChannelDto, ChannelMetadata>(dbContext, time)
{
    /// <summary>
    /// 기록기가 DB 쿼리에서 ID 속성을 가리킬 때 읽으며, 여기서는 채널 행과 채널 일일 통계 행이 함께 쓰는 ID 속성의 이름을 가져옵니다.
    /// </summary>
    protected override string KeyName => nameof(Channel.ChannelId);

    /// <summary>
    /// 기록기가 새 채널을 추가할 때 호출하며, 여기서는 ID와 메타데이터만 채운 채널 행을 만듭니다.
    /// </summary>
    /// <param name="dto">추가할 채널.</param>
    /// <returns>새 채널 행.</returns>
    protected override Channel NewEntity(ChannelDto dto) => new() { ChannelId = dto.ChannelId, Metadata = dto.Metadata };

    /// <summary>
    /// 기록기가 채널을 추가하거나 갱신할 때 호출하며, 여기서는 구독자 수와 그 공개 여부·조회수·영상 수를 채널 행에 옮깁니다.
    /// </summary>
    /// <param name="entity">대상 채널 행.</param>
    /// <param name="dto">API가 반환한 채널.</param>
    protected override void CopyStats(Channel entity, ChannelDto dto)
    {
        entity.SubscriberCount = dto.SubscriberCount;
        entity.HiddenSubscriberCount = dto.HiddenSubscriberCount;
        entity.ViewCount = dto.ViewCount;
        entity.VideoCount = dto.VideoCount;
    }

    /// <summary>
    /// 기록기가 오늘자 통계 행이 없을 때 호출하며, 여기서는 ID·스냅숏 날짜·run만 채운 채널 일일 통계 행을 만듭니다.
    /// </summary>
    /// <param name="dto">통계를 기록할 채널.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>새 채널 일일 통계 행.</returns>
    protected override ChannelStatsDaily NewStats(ChannelDto dto, CollectionRun run) =>
        new() { ChannelId = dto.ChannelId, SnapshotDate = run.SnapshotDate, RunId = run.Id };

    /// <summary>
    /// 기록기가 오늘자 통계를 쓸 때 호출하며, 여기서는 구독자 수·조회수·영상 수를 채널 일일 통계 행에 옮깁니다.
    /// </summary>
    /// <param name="stats">대상 채널 일일 통계 행.</param>
    /// <param name="dto">API가 반환한 채널.</param>
    protected override void CopyStats(ChannelStatsDaily stats, ChannelDto dto)
    {
        stats.SubscriberCount = dto.SubscriberCount;
        stats.ViewCount = dto.ViewCount;
        stats.VideoCount = dto.VideoCount;
    }

    /// <summary>
    /// 기록기가 채널을 추가하거나 메타데이터가 바뀌었을 때 호출하며, 여기서는 채널 메타데이터 이력 행을 만듭니다.
    /// </summary>
    /// <param name="dto">기록할 채널.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>새 채널 메타데이터 이력 행.</returns>
    protected override object NewMetadataHistory(ChannelDto dto, CollectionRun run) => new ChannelMetadataHistory
    {
        ChannelId = dto.ChannelId,
        Metadata = dto.Metadata,
        RecordedDate = run.SnapshotDate,
        RunId = run.Id
    };

    /// <summary>
    /// 기록기가 채널의 상태가 바뀌었을 때 호출하며, 여기서는 채널 상태 이력 행을 만듭니다.
    /// </summary>
    /// <param name="id">채널 ID.</param>
    /// <param name="status">바뀐 뒤의 상태.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>새 채널 상태 이력 행.</returns>
    protected override object NewStatusHistory(string id, CollectionStatus status, CollectionRun run) => new ChannelStatusHistory
    {
        ChannelId = id,
        Status = status,
        RecordedDate = run.SnapshotDate,
        RunId = run.Id
    };
}
