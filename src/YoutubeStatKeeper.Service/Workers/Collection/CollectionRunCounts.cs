namespace YoutubeStatKeeper.Service.Workers.Collection;

/// <summary>
/// 성공한 run에 기록하는 반영 결과 집계입니다.
/// </summary>
/// <param name="SourceCount">소스가 준 영상 ID 수.</param>
/// <param name="VideoCount">API가 반환한 영상 수.</param>
/// <param name="NewVideoCount">새로 추가한 영상 수.</param>
/// <param name="VideoMetadataChangeCount">메타데이터가 바뀐 영상 수.</param>
/// <param name="ChannelCount">반환된 영상이 참조하는 채널 수.</param>
/// <param name="NewChannelCount">새로 추가한 채널 수.</param>
/// <param name="ChannelMetadataChangeCount">메타데이터가 바뀐 채널 수.</param>
/// <param name="UnavailableTransitionCount">이용 불가로 바뀐 영상과 채널 수의 합.</param>
/// <param name="UntrackedTransitionCount">추적 제외로 바뀐 영상과 채널 수의 합.</param>
/// <param name="QuotaUnits">이 run이 쓴 YouTube API 쿼터 유닛.</param>
public sealed record CollectionRunCounts(
    int SourceCount,
    int VideoCount,
    int NewVideoCount,
    int VideoMetadataChangeCount,
    int ChannelCount,
    int NewChannelCount,
    int ChannelMetadataChangeCount,
    int UnavailableTransitionCount,
    int UntrackedTransitionCount,
    int QuotaUnits);
