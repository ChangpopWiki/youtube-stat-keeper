namespace YoutubeStatKeeper.Service.Workers.Collection;

/// <summary>
/// DB 조회를 나눌 묶음 크기를 정하는 상수 모음입니다.
/// </summary>
internal static class DbBatch
{
    /// <summary>
    /// IN 절 하나에 넣을 ID 수입니다.
    /// </summary>
    public const int Size = 500;
}
