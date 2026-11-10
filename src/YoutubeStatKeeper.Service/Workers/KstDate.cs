namespace YoutubeStatKeeper.Service.Workers;

/// <summary>
/// UTC와 한국 표준시(KST) 사이의 시각·날짜 변환을 모은 도우미입니다.
/// </summary>
internal static class KstDate
{
    /// <summary>
    /// UTC에 대한 KST의 오프셋입니다.
    /// </summary>
    public static readonly TimeSpan Offset = TimeSpan.FromHours(9);

    /// <summary>
    /// UTC 시각을 KST 시각으로 바꿉니다.
    /// </summary>
    /// <param name="utc">UTC 시각.</param>
    /// <returns>KST 시각.</returns>
    public static DateTime UtcToKst(DateTime utc) => utc + Offset;

    /// <summary>
    /// KST 시각을 UTC 시각으로 바꿉니다.
    /// </summary>
    /// <param name="kst">KST 시각.</param>
    /// <returns>Kind가 UTC인 시각.</returns>
    public static DateTime KstToUtc(DateTime kst) => DateTime.SpecifyKind(kst - Offset, DateTimeKind.Utc);

    /// <summary>
    /// UTC 시각이 속한 KST 날짜를 구합니다.
    /// </summary>
    /// <param name="utc">UTC 시각.</param>
    /// <returns>KST 날짜.</returns>
    public static DateOnly DateOf(DateTime utc) => DateOnly.FromDateTime(UtcToKst(utc));
}

/// <summary>
/// <see cref="TimeProvider"/>에서 UTC 시각과 KST 날짜를 바로 읽게 하는 확장입니다.
/// </summary>
internal static class TimeProviderExtensions
{
    extension(TimeProvider time)
    {
        /// <summary>
        /// 현재 UTC 시각을 가져옵니다.
        /// </summary>
        public DateTime UtcNow => time.GetUtcNow().UtcDateTime;

        /// <summary>
        /// 오늘의 KST 날짜를 가져옵니다.
        /// </summary>
        public DateOnly KstToday => KstDate.DateOf(time.UtcNow);
    }
}
