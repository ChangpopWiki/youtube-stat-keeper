using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;

namespace YoutubeStatKeeper.Service;

public static class AppStartup
{
    public const string CollectNowArg = "--collect-now";

    public static bool IsCollectNowRequested(string[] args) => args.Contains(CollectNowArg);

    // --collect-now와 함께 쓰며, 소스 이상 가드를 1회 우회한다.
    public const string AllowShrinkArg = "--allow-shrink";

    public static bool IsAllowShrinkRequested(string[] args) => args.Contains(AllowShrinkArg);

    public static async Task InitializeDatabaseAsync(string connectionString, AppDbContext db, ILogger logger)
    {
        EnsureDatabaseDirectory(connectionString, logger);

        await EnsureNotLegacySchemaAsync(db, connectionString);
        await db.Database.MigrateAsync();
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");

        await FailInterruptedRunsAsync(db, logger);
    }

    // 마이그레이션 도입 이전(EnsureCreated)에 만들어진 DB는 테이블이 이미 있어 MigrateAsync가 실패하거나,
    // 더 나쁘게는 일부만 적용될 수 있으므로 기동을 거부한다.
    private static async Task EnsureNotLegacySchemaAsync(AppDbContext db, string connectionString)
    {
        var tables = await db.Database
            .SqlQueryRaw<string>("""SELECT name AS "Value" FROM sqlite_master WHERE type = 'table'""")
            .ToListAsync();

        if (tables.Contains("videos") && !tables.Contains("__EFMigrationsHistory"))
        {
            var dataSource = new SqliteConnectionStringBuilder(connectionString).DataSource;
            throw new InvalidOperationException(
                $"마이그레이션 이력이 없는 구 스키마 DB입니다: {dataSource}. 새 스키마로 이관한 뒤 사용하세요.");
        }
    }

    // 프로세스가 비정상 종료되면 Running run이 남아 이후 run 생성을 막는다(동시 실행 방지 인덱스).
    // 기동 시점에는 이 프로세스가 아직 수집을 시작하지 않았으므로, 남은 Running은 모두 중단된 것이다.
    private static async Task FailInterruptedRunsAsync(AppDbContext db, ILogger logger)
    {
        var interrupted = await db.CollectionRuns
            .Where(r => r.Status == CollectionRunStatus.Running)
            .ToListAsync();
        if (interrupted.Count == 0)
            return;

        foreach (var run in interrupted)
        {
            run.Status = CollectionRunStatus.Failed;
            run.FinishedAt = DateTime.UtcNow;
            run.Error = "프로세스 종료로 중단됨";
        }
        await db.SaveChangesAsync();

        logger.LogWarning("중단된 수집 run {Count}개를 실패로 정리했습니다", interrupted.Count);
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
}
