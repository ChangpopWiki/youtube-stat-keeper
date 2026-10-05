namespace YoutubeStatKeeper.Service.Workers;

internal static class KstDate
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(9);

    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow + Offset);

    public static DateTime UtcToKst(DateTime utc) => utc + Offset;

    public static DateTime KstToUtc(DateTime kst) => DateTime.SpecifyKind(kst - Offset, DateTimeKind.Utc);
}
