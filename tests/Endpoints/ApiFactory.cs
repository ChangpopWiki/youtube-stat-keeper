using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using YoutubeStatKeeper.Service.Data;
using YoutubeStatKeeper.Service.Workers;

namespace YoutubeStatKeeper.Tests.Endpoints;

/// <summary>
/// 임시 SQLite 파일과 더미 설정으로 앱을 띄우는 테스트용 웹 앱 팩터리입니다.
/// 수집 백그라운드 서비스는 제거합니다.
/// </summary>
/// <param name="apiKey">YouTube API 키. null이면 설정하지 않습니다.</param>
/// <param name="timeKst">예정 시각의 기준이 되는 KST 시각.</param>
/// <param name="settings">더 넣을 설정. null이면 넣지 않습니다.</param>
public sealed class ApiFactory(
    string? apiKey = "dummy",
    string timeKst = "00:00",
    IReadOnlyDictionary<string, string>? settings = null) : WebApplicationFactory<Program>
{
    // 앱이 쓸 임시 데이터베이스
    private readonly TestDatabase database = new();

    /// <summary>
    /// 팩터리가 테스트 호스트를 만들 때 호출하며, 여기서는 테스트 설정을 넣고 백그라운드 수집을 뺍니다.
    /// </summary>
    /// <param name="builder">웹 호스트 빌더.</param>
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // 연결 문자열과 더미 설정을 넣습니다.
        builder.UseSetting("ConnectionStrings:Default", database.ConnectionString);
        if (apiKey is not null)
            builder.UseSetting("YouTube:ApiKey", apiKey);
        builder.UseSetting("VideoSource:Type", "cargo");
        builder.UseSetting("VideoSource:Url", "https://example.invalid/api.php?action=cargoquery&fields=Id");
        builder.UseSetting("Collection:TimeKst", timeKst);
        foreach ((string key, string value) in settings ?? new Dictionary<string, string>())
            builder.UseSetting(key, value);

        // 테스트 중에 수집이 돌지 않도록 백그라운드 서비스를 뺍니다.
        builder.ConfigureTestServices(services =>
        {
            List<ServiceDescriptor> schedulers = services
                .Where(d => d.ImplementationType == typeof(RunScheduler))
                .ToList();
            foreach (ServiceDescriptor descriptor in schedulers)
                services.Remove(descriptor);
        });
    }

    /// <summary>
    /// 앱의 DB 컨텍스트로 테스트 데이터를 넣고 저장합니다.
    /// </summary>
    /// <param name="seed">데이터를 추가할 함수.</param>
    /// <returns>저장을 마치면 완료되는 작업.</returns>
    public async Task SeedAsync(Func<AppDbContext, Task> seed)
    {
        using IServiceScope scope = Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await seed(dbContext);
        await dbContext.SaveChangesAsync();
    }

    /// <summary>
    /// 팩터리를 버릴 때 호출하며, 여기서는 호스트를 내린 뒤 연결 풀을 비우고 임시 데이터베이스를 지웁니다.
    /// </summary>
    /// <param name="disposing">True면 관리 자원까지 놓고, false면 종료자에서 호출된 것입니다.</param>
    protected override void Dispose(bool disposing)
    {
        // 호스트를 먼저 내립니다. 종료자에서 호출됐으면 더 할 일이 없습니다.
        base.Dispose(disposing);
        if (disposing is false) return;

        // 파일을 쥔 연결을 놓고 지웁니다.
        SqliteConnection.ClearAllPools();
        database.Dispose();
    }
}
