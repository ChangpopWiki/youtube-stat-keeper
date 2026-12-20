using YoutubeStatKeeper.Service.Data;
using YoutubeStatKeeper.Service.Models;
using YoutubeStatKeeper.Service.YouTube;

namespace YoutubeStatKeeper.Service.Pipeline;

/// <summary>
/// 채널 쪽 DB 쓰기를 모두 맡는 기록기입니다.
/// 반영 규칙은 <see cref="TrackedWriter{TEntity, TDto, TMetadata}"/>에 있고, 여기에는 채널의 필드 매핑만 둡니다.
/// </summary>
/// <param name="dbContext">쓰기를 모을 DB 컨텍스트. 저장은 호출자가 합니다.</param>
/// <param name="time">갱신 시각에 쓰는 시계.</param>
public class ChannelWriter(AppDbContext dbContext, TimeProvider time)
    : TrackedWriter<Channel, ChannelDto, ChannelMetadata>(dbContext, time)
{
    /// <summary>
    /// 기록기가 DB 쿼리에서 ID 속성을 가리킬 때 읽으며, 여기서는 채널 행의 ID 속성 이름을 가져옵니다.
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
    protected override void CopyCurrentStats(Channel entity, ChannelDto dto)
    {
        entity.SubscriberCount = dto.SubscriberCount;
        entity.HiddenSubscriberCount = dto.HiddenSubscriberCount;
        entity.ViewCount = dto.ViewCount;
        entity.VideoCount = dto.VideoCount;
    }

    /// <summary>
    /// 기록기가 채널마다 이번 run의 통계를 남길 때 호출하며, 여기서는 구독자 수·조회수·영상 수를 담은 채널 통계 이력 행을 만듭니다.
    /// </summary>
    /// <param name="dto">통계를 기록할 채널.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>새 채널 통계 이력 행.</returns>
    protected override object NewStatsHistory(ChannelDto dto, Run run) => new ChannelStatsHistory
    {
        ChannelId = dto.ChannelId,
        RunId = run.Id,
        SubscriberCount = dto.SubscriberCount,
        ViewCount = dto.ViewCount,
        VideoCount = dto.VideoCount
    };

    /// <summary>
    /// 기록기가 채널을 추가하거나 메타데이터가 바뀌었을 때 호출하며, 여기서는 채널 메타데이터 이력 행을 만듭니다.
    /// </summary>
    /// <param name="dto">기록할 채널.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>새 채널 메타데이터 이력 행.</returns>
    protected override object NewMetadataHistory(ChannelDto dto, Run run) => new ChannelMetadataHistory
    {
        ChannelId = dto.ChannelId,
        Metadata = dto.Metadata,
        RecordedDate = KstDate.DateOf(run.StartedAt),
        RunId = run.Id
    };

    /// <summary>
    /// 기록기가 채널의 상태가 바뀌었을 때 호출하며, 여기서는 채널 상태 이력 행을 만듭니다.
    /// </summary>
    /// <param name="id">채널 ID.</param>
    /// <param name="status">바뀐 뒤의 상태.</param>
    /// <param name="run">이번 run.</param>
    /// <returns>새 채널 상태 이력 행.</returns>
    protected override object NewStatusHistory(string id, TrackingStatus status, Run run) => new ChannelStatusHistory
    {
        ChannelId = id,
        Status = status,
        RecordedDate = KstDate.DateOf(run.StartedAt),
        RunId = run.Id
    };
}
