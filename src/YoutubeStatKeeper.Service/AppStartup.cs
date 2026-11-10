using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Service.Workers.Collection;

namespace YoutubeStatKeeper.Service;

/// <summary>
/// 앱 기동 시 명령줄 해석, 연결 문자열 해석, DB 초기화, 즉시 수집을 맡는 도우미입니다.
/// 중단된 run 정리는 상주 서비스로 기동할 때만 하므로 여기서 다루지 않습니다.
/// </summary>
public static class AppStartup
{
    /// <summary>
    /// 웹 호스트 없이 한 번 수집하고 끝내는 즉시 수집 모드의 명령줄 인수입니다.
    /// </summary>
    public const string CollectNowArg = "--collect-now";

    /// <summary>
    /// --collect-now와 함께 쓰며, 소스 이상 가드를 1회 우회하는 명령줄 인수입니다.
    /// </summary>
    public const string AllowShrinkArg = "--allow-shrink";

    // 연결 문자열을 설정하지 않았을 때 쓰는 SQLite 파일
    private const string DefaultConnectionString = "Data Source=data/youtube-stat-keeper.db";

    // DB 파일 대신 메모리를 쓰는 SQLite 데이터 원본
    private const string InMemoryDataSource = ":memory:";

    /// <summary>
    /// 즉시 수집 모드를 요청했는지 확인합니다.
    /// </summary>
    /// <param name="args">명령줄 인수.</param>
    /// <returns><see cref="CollectNowArg"/>가 있으면 true, 없으면 false.</returns>
    public static bool IsCollectNowRequested(string[] args) => args.Contains(CollectNowArg);

    /// <summary>
    /// 소스 이상 가드 우회를 요청했는지 확인합니다.
    /// </summary>
    /// <param name="args">명령줄 인수.</param>
    /// <returns><see cref="AllowShrinkArg"/>가 있으면 true, 없으면 false.</returns>
    public static bool IsAllowShrinkRequested(string[] args) => args.Contains(AllowShrinkArg);

    /// <summary>
    /// 설정된 연결 문자열의 상대 경로 DataSource를 cwd가 아니라 ContentRoot 기준으로 풉니다.
    /// dotnet watch는 cwd를 프로젝트 디렉터리로 바꾸므로, 그대로 두면 실행 방식에 따라
    /// DB 파일이 다른 곳(src/.../data/ 등)에 생깁니다. 절대 경로와 :memory:는 그대로 둡니다.
    /// </summary>
    /// <param name="configured">설정된 연결 문자열. 없으면 기본값을 씁니다.</param>
    /// <param name="contentRootPath">앱의 ContentRoot 경로.</param>
    /// <returns>DataSource를 절대 경로로 바꾼 연결 문자열.</returns>
    public static string ResolveConnectionString(string? configured, string contentRootPath)
    {
        // 상대 경로 파일이면 ContentRoot 기준 절대 경로로 바꿉니다.
        var builder = new SqliteConnectionStringBuilder(configured ?? DefaultConnectionString);
        bool isRelativeFilePath = string.IsNullOrWhiteSpace(builder.DataSource) is false
            && builder.DataSource != InMemoryDataSource
            && Path.IsPathRooted(builder.DataSource) is false;
        if (isRelativeFilePath)
            builder.DataSource = Path.GetFullPath(Path.Combine(contentRootPath, builder.DataSource));

        return builder.ToString();
    }

    /// <summary>
    /// DB 디렉터리를 만들고, 마이그레이션과 WAL 설정을 적용합니다.
    /// 남은 Running run은 건드리지 않습니다. 즉시 수집도 이 초기화를 거치므로, 여기서 정리하면 실행 중인 서비스의 run을 끊습니다.
    /// </summary>
    /// <param name="connectionString">해석을 마친 연결 문자열.</param>
    /// <param name="dbContext">초기화할 DB 컨텍스트.</param>
    /// <param name="logger">로거.</param>
    /// <returns>초기화를 마치면 완료되는 작업.</returns>
    public static async Task InitializeDatabaseAsync(string connectionString, AppDbContext dbContext, ILogger logger)
    {
        EnsureDatabaseDirectory(connectionString, logger);
        await dbContext.Database.MigrateAsync();
        await dbContext.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
    }

    /// <summary>
    /// 수동 수집을 한 번 실행하고 프로세스 종료 코드를 돌려줍니다.
    /// </summary>
    /// <param name="collectionService">수집 서비스.</param>
    /// <param name="allowShrink">True면 소스 이상 가드를 우회하고, false면 가드를 적용합니다.</param>
    /// <param name="logger">로거.</param>
    /// <returns>성공하면 0, 실패하거나 소스 이상으로 중단(Aborted)되면 1.</returns>
    public static async Task<int> CollectNowAsync(CollectionService collectionService, bool allowShrink, ILogger logger)
    {
        logger.LogInformation("즉시 수집을 실행합니다 ({Arg})", CollectNowArg);
        try
        {
            CollectionRun? run = await collectionService.RunAsync(CollectionRunTrigger.Manual, allowShrink);
            return run?.Status == CollectionRunStatus.Aborted ? 1 : 0;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "즉시 수집이 실패했습니다");
            return 1;
        }
    }

    /// <summary>
    /// DB 파일이 들어갈 디렉터리를 만듭니다. 만들지 못해도 경고만 남깁니다.
    /// </summary>
    /// <param name="connectionString">해석을 마친 연결 문자열.</param>
    /// <param name="logger">로거.</param>
    private static void EnsureDatabaseDirectory(string connectionString, ILogger logger)
    {
        // 파일을 쓰지 않는 DB면 만들 디렉터리가 없습니다.
        string dataSource = new SqliteConnectionStringBuilder(connectionString).DataSource;
        if (string.IsNullOrWhiteSpace(dataSource) || dataSource == InMemoryDataSource)
            return;

        // 경로에 디렉터리가 없으면 만들 것이 없습니다.
        string? directory = Path.GetDirectoryName(dataSource);
        if (string.IsNullOrEmpty(directory))
            return;

        // 디렉터리를 만들고, 실패하면 경고만 남깁니다.
        try
        {
            Directory.CreateDirectory(directory);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "데이터베이스 디렉터리를 만들지 못했습니다: {Directory}", directory);
        }
    }
}
