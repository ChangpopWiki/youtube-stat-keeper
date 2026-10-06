using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Service.Workers;
using YoutubeStatKeeper.Service.Workers.Collection;

namespace YoutubeStatKeeper.Service;

public static class AppStartup
{
    public const string CollectNowArg = "--collect-now";

    public static bool IsCollectNowRequested(string[] args) => args.Contains(CollectNowArg);

    // --collect-now와 함께 쓰며, 소스 이상 가드를 1회 우회한다.
    public const string AllowShrinkArg = "--allow-shrink";

    public static bool IsAllowShrinkRequested(string[] args) => args.Contains(AllowShrinkArg);

    private const string DefaultConnectionString = "Data Source=data/youtube-stat-keeper.db";

    // 상대 경로 DataSource는 cwd 기준이 아니라 ContentRoot 기준으로 푼다.
    // dotnet watch는 cwd를 프로젝트 디렉터리로 바꾸므로, 그대로 두면 실행 방식에 따라
    // DB 파일이 다른 곳(src/.../data/ 등)에 생긴다. 절대 경로와 :memory:는 그대로 둔다.
    public static string ResolveConnectionString(string? configured, string contentRootPath)
    {
        var builder = new SqliteConnectionStringBuilder(configured ?? DefaultConnectionString);
        if (!string.IsNullOrWhiteSpace(builder.DataSource)
            && builder.DataSource != ":memory:"
            && !Path.IsPathRooted(builder.DataSource))
            builder.DataSource = Path.GetFullPath(Path.Combine(contentRootPath, builder.DataSource));
        return builder.ToString();
    }

    public static async Task InitializeDatabaseAsync(string connectionString, AppDbContext db, TimeProvider time, ILogger logger)
    {
        EnsureDatabaseDirectory(connectionString, logger);

        await db.Database.MigrateAsync();
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");

        await FailInterruptedRunsAsync(db, time, logger);
    }

    // 프로세스 종료 코드를 반환한다. 소스 이상으로 중단(Aborted)된 경우도 실패(1)로 본다.
    public static async Task<int> CollectNowAsync(CollectionService collectionService, bool allowShrink, ILogger logger)
    {
        logger.LogInformation("즉시 수집을 실행합니다 ({Arg})", CollectNowArg);
        try
        {
            var run = await collectionService.RunAsync(CollectionRunTrigger.Manual, allowShrink);
            return run?.Status == CollectionRunStatus.Aborted ? 1 : 0;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "즉시 수집이 실패했습니다");
            return 1;
        }
    }

    // 프로세스가 비정상 종료되면 Running run이 남아 이후 run 생성을 막는다(동시 실행 방지 인덱스).
    // 기동 시점에는 이 프로세스가 아직 수집을 시작하지 않았으므로, 남은 Running은 모두 중단된 것이다.
    private static async Task FailInterruptedRunsAsync(AppDbContext db, TimeProvider time, ILogger logger)
    {
        var interrupted = await db.CollectionRuns
            .Where(r => r.Status == CollectionRunStatus.Running)
            .ToListAsync();
        if (interrupted.Count == 0)
            return;

        foreach (var run in interrupted)
        {
            run.Status = CollectionRunStatus.Failed;
            run.FinishedAt = time.UtcNow;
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
