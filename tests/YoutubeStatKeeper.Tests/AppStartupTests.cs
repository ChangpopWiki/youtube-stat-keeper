using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Service;
using YoutubeStatKeeper.Service.Workers.Collection;
using YoutubeStatKeeper.Tests.Workers.Collection;

namespace YoutubeStatKeeper.Tests;

/// <summary>
/// <see cref="AppStartup"/>의 명령줄 해석, 연결 문자열 해석, DB 초기화, 즉시 수집을 검증하는 테스트입니다.
/// </summary>
public class AppStartupTests : IDisposable
{
    // 테스트 DB 파일을 만들 임시 디렉터리
    private readonly string directoryPath = Path.Combine(Path.GetTempPath(), $"ysk-startup-{Guid.NewGuid():N}");

    /// <summary>
    /// 인수 목록 어디에든 --collect-now가 있으면 요청으로 보는지 확인합니다.
    /// </summary>
    [Test]
    public async Task IsCollectNowRequested_Present_ReturnsTrue()
    {
        // Act & Assert
        // 위치와 관계없이 true여야 합니다.
        await Assert.That(AppStartup.IsCollectNowRequested(["--collect-now"])).IsTrue();
        await Assert.That(AppStartup.IsCollectNowRequested(["foo", "--collect-now"])).IsTrue();
        await Assert.That(AppStartup.IsCollectNowRequested(["--collect-now", "bar"])).IsTrue();
    }

    /// <summary>
    /// --collect-now가 없거나 모양이 다르면 요청으로 보지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task IsCollectNowRequested_AbsentOrDifferent_ReturnsFalse()
    {
        // Act & Assert
        // 정확히 같은 인수가 아니면 false여야 합니다.
        await Assert.That(AppStartup.IsCollectNowRequested([])).IsFalse();
        await Assert.That(AppStartup.IsCollectNowRequested(["--collect"])).IsFalse();
        await Assert.That(AppStartup.IsCollectNowRequested(["collect-now"])).IsFalse();
        await Assert.That(AppStartup.IsCollectNowRequested(["--collect-now=false"])).IsFalse();
    }

    /// <summary>
    /// 인수 목록에 --allow-shrink가 있으면 요청으로 보는지 확인합니다.
    /// </summary>
    [Test]
    public async Task IsAllowShrinkRequested_Present_ReturnsTrue()
    {
        // Act & Assert
        // 단독이든 함께든 true여야 하고, 인수 이름이 맞아야 합니다.
        await Assert.That(AppStartup.IsAllowShrinkRequested(["--allow-shrink"])).IsTrue();
        await Assert.That(AppStartup.IsAllowShrinkRequested(["--collect-now", "--allow-shrink"])).IsTrue();
        await Assert.That(AppStartup.AllowShrinkArg).IsEqualTo("--allow-shrink");
    }

    /// <summary>
    /// --allow-shrink가 없거나 모양이 다르면 요청으로 보지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task IsAllowShrinkRequested_AbsentOrDifferent_ReturnsFalse()
    {
        // Act & Assert
        // 정확히 같은 인수가 아니면 false여야 합니다.
        await Assert.That(AppStartup.IsAllowShrinkRequested([])).IsFalse();
        await Assert.That(AppStartup.IsAllowShrinkRequested(["--collect-now"])).IsFalse();
        await Assert.That(AppStartup.IsAllowShrinkRequested(["allow-shrink"])).IsFalse();
        await Assert.That(AppStartup.IsAllowShrinkRequested(["--allow-shrink=true"])).IsFalse();
    }

    /// <summary>
    /// 상대 경로나 미설정 연결 문자열을 ContentRoot 기준으로 푸는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ResolveConnectionString_RelativeOrMissing_ResolvesAgainstContentRoot()
    {
        // Arrange
        // ContentRoot 경로를 준비합니다.
        string root = Path.Combine(Path.GetTempPath(), "app");

        // Act
        // 상대 경로와 미설정 연결 문자열을 풉니다.
        string relative = AppStartup.ResolveConnectionString("Data Source=data/x.db", root);
        string missing = AppStartup.ResolveConnectionString(null, root);

        // Assert
        // 둘 다 ContentRoot 아래 경로여야 합니다.
        await Assert.That(new SqliteConnectionStringBuilder(relative).DataSource).IsEqualTo(Path.Combine(root, "data", "x.db"));
        await Assert.That(new SqliteConnectionStringBuilder(missing).DataSource)
            .IsEqualTo(Path.Combine(root, "data", "youtube-stat-keeper.db"));
    }

    /// <summary>
    /// 절대 경로와 :memory:는 그대로 두는지 확인합니다.
    /// </summary>
    /// <param name="dataSource">설정된 데이터 원본.</param>
    [Test]
    [Arguments("/var/lib/app/x.db")]
    [Arguments(":memory:")]
    public async Task ResolveConnectionString_AbsoluteOrMemory_Unchanged(string dataSource)
    {
        // Act
        // 연결 문자열을 풉니다.
        string resolved = AppStartup.ResolveConnectionString($"Data Source={dataSource}", "/somewhere");

        // Assert
        // 데이터 원본이 그대로여야 합니다.
        await Assert.That(new SqliteConnectionStringBuilder(resolved).DataSource).IsEqualTo(dataSource);
    }

    /// <summary>
    /// 없는 디렉터리를 만들고 DB 파일을 만드는지 확인합니다.
    /// </summary>
    [Test]
    public async Task InitializeDatabaseAsync_MissingDirectory_CreatesDirectoryAndDatabase()
    {
        // Arrange
        // 아직 없는 중첩 경로를 준비합니다.
        string databasePath = Path.Combine(directoryPath, "nested", "test.db");
        string connectionString = $"Data Source={databasePath}";
        await using AppDbContext dbContext = CreateContext(connectionString);

        // Act
        // 초기화합니다.
        await AppStartup.InitializeDatabaseAsync(connectionString, dbContext, NullLogger.Instance);

        // Assert
        // 디렉터리와 파일이 생겨야 합니다.
        await Assert.That(Directory.Exists(Path.GetDirectoryName(databasePath))).IsTrue();
        await Assert.That(File.Exists(databasePath)).IsTrue();
    }

    /// <summary>
    /// :memory: 데이터 원본으로도 초기화가 실패하지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task InitializeDatabaseAsync_MemoryDataSource_DoesNotThrow()
    {
        // Arrange
        // 연결을 열어 둔 채 컨텍스트를 만듭니다. :memory:는 연결마다 별도 DB이므로, 연결을 유지해야 마이그레이션 결과가 보입니다.
        const string connectionString = "Data Source=:memory:";
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();
        await using var dbContext = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);

        // Act & Assert
        // 예외 없이 끝나야 합니다.
        await AppStartup.InitializeDatabaseAsync(connectionString, dbContext, NullLogger.Instance);
    }

    /// <summary>
    /// 새 DB에 마이그레이션 이력과 run 테이블을 만드는지 확인합니다.
    /// </summary>
    [Test]
    public async Task InitializeDatabaseAsync_FreshDatabase_CreatesMigrationHistoryAndRunsTable()
    {
        // Arrange
        // 새 DB 파일 경로를 준비합니다.
        string connectionString = $"Data Source={Path.Combine(directoryPath, "fresh.db")}";
        await using AppDbContext dbContext = CreateContext(connectionString);

        // Act
        // 초기화합니다.
        await AppStartup.InitializeDatabaseAsync(connectionString, dbContext, NullLogger.Instance);

        // Assert
        // 마이그레이션 이력과 run 테이블이 있어야 합니다.
        List<string> tables = await TableNamesAsync(dbContext);
        await Assert.That(tables).Contains("__EFMigrationsHistory");
        await Assert.That(tables).Contains("collection_runs");
    }

    /// <summary>
    /// 초기화가 남아 있는 Running run을 건드리지 않는지 확인합니다. 즉시 수집도 초기화를 거치므로, 여기서 정리하면 실행 중인 서비스의 run을 끊습니다.
    /// </summary>
    [Test]
    public async Task InitializeDatabaseAsync_RunningRun_IsLeftRunning()
    {
        // Arrange
        // 초기화한 DB에 Running run을 남깁니다.
        string connectionString = $"Data Source={Path.Combine(directoryPath, "running.db")}";
        await SeedRunningRunAsync(connectionString);

        // Act
        // 다른 프로세스가 기동한 것처럼 초기화합니다.
        await using AppDbContext dbContext = CreateContext(connectionString);
        await AppStartup.InitializeDatabaseAsync(connectionString, dbContext, NullLogger.Instance);

        // Assert
        // run이 그대로 Running이어야 합니다.
        CollectionRun run = await dbContext.CollectionRuns.SingleAsync();
        await Assert.That(run.Status).IsEqualTo(CollectionRunStatus.Running);
        await Assert.That(run.FinishedAt).IsNull();
    }

    /// <summary>
    /// 다른 수집이 실행 중일 때 즉시 수집의 기동 경로(초기화 후 수집)가 종료 코드 1로 끝나고 그 run을 건드리지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task CollectNowAsync_AnotherRunRunning_ReturnsOneAndLeavesItRunning()
    {
        // Arrange
        // 실행 중인 서비스의 run을 남기고, 즉시 수집 프로세스처럼 초기화합니다.
        string connectionString = $"Data Source={Path.Combine(directoryPath, "collect-now.db")}";
        await SeedRunningRunAsync(connectionString);
        await using AppDbContext dbContext = CreateContext(connectionString);
        await AppStartup.InitializeDatabaseAsync(connectionString, dbContext, NullLogger.Instance);
        CollectionService collectionService = CollectionFixtures.CreateService(
            dbContext, CollectionFixtures.SourceOf("vid00000001"), CollectionFixtures.YouTubeReturningAll());

        // Act
        // 즉시 수집합니다.
        int exitCode = await AppStartup.CollectNowAsync(collectionService, allowShrink: false, NullLogger.Instance);

        // Assert
        // 실패로 끝나고, 기존 run 하나만 Running으로 남으며, 아무것도 반영되지 않아야 합니다.
        await using AppDbContext verifyContext = CreateContext(connectionString);
        await Assert.That(exitCode).IsEqualTo(1);
        CollectionRun run = await verifyContext.CollectionRuns.SingleAsync();
        await Assert.That(run.Status).IsEqualTo(CollectionRunStatus.Running);
        await Assert.That(await verifyContext.Videos.CountAsync()).IsEqualTo(0);
    }

    /// <summary>
    /// DB를 초기화하고 Running run 하나를 남깁니다.
    /// </summary>
    /// <param name="connectionString">SQLite 연결 문자열.</param>
    /// <returns>저장하면 완료되는 작업.</returns>
    private static async Task SeedRunningRunAsync(string connectionString)
    {
        await using AppDbContext dbContext = CreateContext(connectionString);
        await AppStartup.InitializeDatabaseAsync(connectionString, dbContext, NullLogger.Instance);
        dbContext.CollectionRuns.Add(new CollectionRun
        {
            SnapshotDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Trigger = CollectionRunTrigger.Scheduled,
            Status = CollectionRunStatus.Running,
            StartedAt = DateTime.UtcNow
        });
        await dbContext.SaveChangesAsync();
    }

    /// <summary>
    /// DB의 테이블 이름을 모두 읽습니다.
    /// </summary>
    /// <param name="dbContext">DB 컨텍스트.</param>
    /// <returns>테이블 이름 목록.</returns>
    private static async Task<List<string>> TableNamesAsync(AppDbContext dbContext) =>
        await dbContext.Database
            .SqlQueryRaw<string>("""SELECT name AS "Value" FROM sqlite_master WHERE type = 'table'""")
            .ToListAsync();

    /// <summary>
    /// 주어진 연결 문자열로 DB 컨텍스트를 만듭니다.
    /// </summary>
    /// <param name="connectionString">SQLite 연결 문자열.</param>
    /// <returns>새 DB 컨텍스트.</returns>
    private static AppDbContext CreateContext(string connectionString) => new(
        new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connectionString)
            .Options);

    /// <summary>
    /// 테스트 프레임워크가 테스트를 마친 뒤 호출하며, 여기서는 임시 디렉터리를 지웁니다.
    /// </summary>
    public void Dispose()
    {
        if (Directory.Exists(directoryPath))
            Directory.Delete(directoryPath, recursive: true);
    }
}
