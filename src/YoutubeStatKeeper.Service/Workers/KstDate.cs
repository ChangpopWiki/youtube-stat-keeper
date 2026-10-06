namespace YoutubeStatKeeper.Service.Workers;

internal static class KstDate
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(9);

    public static DateTime UtcToKst(DateTime utc) => utc + Offset;

    public static DateTime KstToUtc(DateTime kst) => DateTime.SpecifyKind(kst - Offset, DateTimeKind.Utc);

    public static DateOnly DateOf(DateTime utc) => DateOnly.FromDateTime(UtcToKst(utc));
}

internal static class TimeProviderExtensions
{
    extension(TimeProvider time)
    {
        public DateTime UtcNow => time.GetUtcNow().UtcDateTime;

        public DateOnly KstToday => KstDate.DateOf(time.UtcNow);
    }
}
