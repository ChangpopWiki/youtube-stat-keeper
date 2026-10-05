using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Service.Workers;

namespace YoutubeStatKeeper.Tests.Endpoints;

// 임시 SQLite 파일 + 더미 설정으로 앱을 띄운다. 수집 백그라운드 서비스는 제거한다.
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"ysk-api-{Guid.NewGuid():N}.db");
    private readonly string? _apiKey;
    private readonly string _timeKst;

    public ApiFactory(string? apiKey = "dummy", string timeKst = "00:00")
    {
        _apiKey = apiKey;
        _timeKst = timeKst;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Default", $"Data Source={_path}");
        if (_apiKey is not null)
            builder.UseSetting("YouTube:ApiKey", _apiKey);
        builder.UseSetting("VideoSource:Type", "cargo");
        builder.UseSetting("VideoSource:Url", "https://example.invalid/api.php?action=cargoquery&fields=Id");
        builder.UseSetting("Collection:TimeKst", _timeKst);
        builder.ConfigureTestServices(services =>
        {
            foreach (var d in services.Where(d => d.ImplementationType == typeof(CollectionBackgroundService)).ToList())
                services.Remove(d);
        });
    }

    public async Task SeedAsync(Func<AppDbContext, Task> seed)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await seed(db);
        await db.SaveChangesAsync();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        SqliteConnection.ClearAllPools();
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" })
            if (File.Exists(f)) File.Delete(f);
    }
}
