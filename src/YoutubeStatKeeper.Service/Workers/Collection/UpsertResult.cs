namespace YoutubeStatKeeper.Service.Workers.Collection;

/// <summary>
/// 영상이나 채널을 반영한 결과 집계입니다.
/// </summary>
/// <param name="NewCount">새로 추가한 항목 수.</param>
/// <param name="MetadataChangeCount">메타데이터가 바뀐 항목 수.</param>
public sealed record UpsertResult(int NewCount, int MetadataChangeCount);
