using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using YoutubeStatKeeper.Core.Data;

namespace YoutubeStatKeeper.Service.Workers.Collection;

public class CollectionSummaryWriter(AppDbContext db, ILogger<CollectionSummaryWriter> logger)
{
    public async Task WriteAsync(CollectionSummary summary)
    {
        try
        {
            var dataSource = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(db.Database.GetConnectionString()).DataSource;
            var logDir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dataSource))!, "log");
            Directory.CreateDirectory(logDir);
            var logPath = Path.Combine(logDir, "collection.log");

            var line = $"[{KstDate.UtcToKst(DateTime.UtcNow):yyyy-MM-dd HH:mm:ss} KST] 수집 성공 " +
                       $"영상 {summary.VideoCount}개 (신규 {summary.NewVideoCount}, 메타데이터 변경 {summary.VideoMetadataChangeCount}) " +
                       $"채널 {summary.ChannelCount}개 (신규 {summary.NewChannelCount}, 메타데이터 변경 {summary.ChannelMetadataChangeCount}) " +
                       $"이용 불가 전이 {summary.UnavailableTransitions}, 추적 제외 {summary.UntrackedTransitions} " +
                       $"쿼터 {summary.QuotaUnits}유닛 " +
                       $"소요 {summary.DurationSeconds:F1}초";
            await File.AppendAllTextAsync(logPath, line + Environment.NewLine);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "수집 요약 로그를 작성하지 못했습니다");
        }
    }
}

public class CollectionSummary
{
    public int VideoCount { get; init; }
    public int NewVideoCount { get; init; }
    public int VideoMetadataChangeCount { get; init; }
    public int ChannelCount { get; init; }
    public int NewChannelCount { get; init; }
    public int ChannelMetadataChangeCount { get; init; }
    public int UnavailableTransitions { get; init; }
    public int UntrackedTransitions { get; init; }
    public int QuotaUnits { get; init; }
    public double DurationSeconds { get; init; }
}
