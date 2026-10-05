using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using YoutubeStatKeeper.Core.Data;

namespace YoutubeStatKeeper.Service;

public static class AppStartup
{
    public const string CollectNowArg = "--collect-now";

    public static bool IsCollectNowRequested(string[] args) => args.Contains(CollectNowArg);

    // EnsureCreatedAsync는 기존 DB에 모델 변경을 적용하지 않으므로, 이후 추가된 스키마 변경은 여기서 멱등하게 적용한다.
    private static readonly string[] SchemaUpgrades =
    [
        """CREATE INDEX IF NOT EXISTS "IX_video_stats_daily_snapshot_date" ON "video_stats_daily" ("snapshot_date");""",
        """CREATE INDEX IF NOT EXISTS "IX_channel_stats_daily_snapshot_date" ON "channel_stats_daily" ("snapshot_date");""",
        """CREATE TABLE IF NOT EXISTS "video_status_history" ("id" INTEGER NOT NULL CONSTRAINT "PK_video_status_history" PRIMARY KEY AUTOINCREMENT, "video_id" TEXT NOT NULL, "status" TEXT NOT NULL, "recorded_date" TEXT NOT NULL, CONSTRAINT "FK_video_status_history_videos_video_id" FOREIGN KEY ("video_id") REFERENCES "videos" ("video_id") ON DELETE CASCADE);""",
        """CREATE INDEX IF NOT EXISTS "IX_video_status_history_video_id" ON "video_status_history" ("video_id");""",
        """CREATE TABLE IF NOT EXISTS "channel_status_history" ("id" INTEGER NOT NULL CONSTRAINT "PK_channel_status_history" PRIMARY KEY AUTOINCREMENT, "channel_id" TEXT NOT NULL, "status" TEXT NOT NULL, "recorded_date" TEXT NOT NULL, CONSTRAINT "FK_channel_status_history_channels_channel_id" FOREIGN KEY ("channel_id") REFERENCES "channels" ("channel_id") ON DELETE CASCADE);""",
        """CREATE INDEX IF NOT EXISTS "IX_channel_status_history_channel_id" ON "channel_status_history" ("channel_id");"""
    ];

    public static async Task InitializeDatabaseAsync(string connectionString, AppDbContext db, ILogger logger)
    {
        EnsureDatabaseDirectory(connectionString, logger);

        var created = await db.Database.EnsureCreatedAsync();
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");

        // 새로 만든 DB에는 모델 기준으로 인덱스까지 만들어지므로, 업그레이드는 기존 DB에만 적용한다.
        if (!created)
        {
            foreach (var sql in SchemaUpgrades)
                await db.Database.ExecuteSqlRawAsync(sql);

            await EnsureTrackedColumnsAsync(db);
        }
    }

    private static void EnsureDatabaseDirectory(string connectionString, ILogger logger)
    {
        var dataSource = new SqliteConnectionStringBuilder(connectionString).DataSource;
        if (string.IsNullOrWhiteSpace(dataSource) || dataSource == ":memory:")
            return;

        var dir = Path.GetDirectoryName(dataSource);
        if (string.IsNullOrEmpty(dir))
            return;

        try
        {
            Directory.CreateDirectory(dir);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "데이터베이스 디렉터리를 만들지 못했습니다: {Directory}", dir);
        }
    }

    // SQLite의 ALTER TABLE ... ADD COLUMN에는 IF NOT EXISTS가 없으므로
    // PRAGMA table_info로 존재 확인 후 추가한다.
    private static async Task EnsureTrackedColumnsAsync(AppDbContext db)
    {
        var videoColumns = await db.Database
            .SqlQueryRaw<string>("""SELECT name AS "Value" FROM pragma_table_info('videos')""")
            .ToListAsync();
        if (!videoColumns.Contains("is_tracked"))
            await db.Database.ExecuteSqlRawAsync("""ALTER TABLE "videos" ADD COLUMN "is_tracked" INTEGER NOT NULL DEFAULT 1;""");

        var channelColumns = await db.Database
            .SqlQueryRaw<string>("""SELECT name AS "Value" FROM pragma_table_info('channels')""")
            .ToListAsync();
        if (!channelColumns.Contains("is_tracked"))
            await db.Database.ExecuteSqlRawAsync("""ALTER TABLE "channels" ADD COLUMN "is_tracked" INTEGER NOT NULL DEFAULT 1;""");
    }
}
