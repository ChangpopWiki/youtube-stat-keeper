namespace YoutubeStatKeeper.Core.Models;

// 변경 감지와 이력 기록의 단위. 값 비교(record)로 변경 여부를 판단한다.
public sealed record ChannelMetadata(
    string Title,
    string? Description,
    string? CustomUrl,
    DateTime? PublishedAt);
