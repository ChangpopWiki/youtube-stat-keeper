using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using YoutubeStatKeeper.Service.Data;

namespace YoutubeStatKeeper.Tests;

/// <summary>
/// 테스트마다 임시 디렉터리에 만들고, 테스트가 끝나면 디렉터리째 지우는 SQLite 데이터베이스입니다.
/// </summary>
public sealed class TestDatabase : IDisposable
{
    // 데이터베이스 파일과 WAL·SHM 파일이 함께 들어가는 디렉터리
    private readonly string directoryPath = Path.Combine(Path.GetTempPath(), $"ysk-test-{Guid.NewGuid():N}");

    /// <summary>
    /// 임시 디렉터리를 만듭니다.
    /// </summary>
    public TestDatabase()
    {
        Directory.CreateDirectory(directoryPath);
    }

    /// <summary>
    /// 데이터베이스 파일 경로를 가져옵니다.
    /// </summary>
    public string FilePath => Path.Combine(directoryPath, "test.db");

    /// <summary>
    /// 데이터베이스 파일을 가리키는 연결 문자열을 가져옵니다.
    /// </summary>
    public string ConnectionString => $"Data Source={FilePath}";

    /// <summary>
    /// 이 데이터베이스에 연결하는 새 DB 컨텍스트를 만듭니다.
    /// </summary>
    /// <param name="interceptor">명령을 가로챌 인터셉터. 없으면 걸지 않습니다.</param>
    /// <returns>새 DB 컨텍스트.</returns>
    public AppDbContext CreateContext(IInterceptor? interceptor = null)
    {
        DbContextOptionsBuilder<AppDbContext> builder = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(ConnectionString);
        if (interceptor is not null)
            builder.AddInterceptors(interceptor);

        return new AppDbContext(builder.Options);
    }

    /// <summary>
    /// 마이그레이션을 적용해 빈 스키마를 만듭니다.
    /// </summary>
    /// <returns>마이그레이션을 마치면 완료되는 작업.</returns>
    public async Task MigrateAsync()
    {
        await using AppDbContext dbContext = CreateContext();
        await dbContext.Database.MigrateAsync();
    }

    /// <summary>
    /// 이 데이터베이스를 쓰는 테스트가 끝날 때 호출하며, 여기서는 임시 디렉터리를 지웁니다.
    /// </summary>
    public void Dispose()
    {
        if (Directory.Exists(directoryPath))
            Directory.Delete(directoryPath, recursive: true);
    }
}
