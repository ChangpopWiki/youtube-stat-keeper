namespace YoutubeStatKeeper.Service.Models;

/// <summary>
/// 변경 감지와 이력 기록의 단위가 되는 채널 메타데이터입니다.
/// 값 비교(record)로 변경 여부를 판단합니다.
/// </summary>
/// <param name="Title">채널 제목.</param>
/// <param name="Description">채널 설명.</param>
/// <param name="CustomUrl">채널의 사용자 지정 URL(핸들).</param>
/// <param name="PublishedAt">채널을 만든 UTC 시각.</param>
public sealed record ChannelMetadata(
    string Title,
    string? Description,
    string? CustomUrl,
    DateTime? PublishedAt);
