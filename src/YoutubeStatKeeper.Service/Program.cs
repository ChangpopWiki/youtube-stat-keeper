using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.VideoSource;
using YoutubeStatKeeper.Core.YouTube;
using YoutubeStatKeeper.Service;
using YoutubeStatKeeper.Service.Endpoints;
using YoutubeStatKeeper.Service.Workers;
using YoutubeStatKeeper.Service.Workers.Collection;

var builder = WebApplication.CreateBuilder(args);

// Database
// 상대 경로 DataSource는 cwd 기준이 아니라 ContentRoot 기준으로 푼다.
// dotnet watch는 cwd를 프로젝트 디렉터리로 바꾸므로, 그대로 두면 실행 방식에 따라
// DB 파일이 다른 곳(src/.../data/ 등)에 생긴다. 절대 경로와 :memory:는 그대로 둔다.
var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? "Data Source=data/youtube-stat-keeper.db";
{
    var dsb = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(connectionString);
    if (!string.IsNullOrWhiteSpace(dsb.DataSource)
        && dsb.DataSource != ":memory:"
        && !Path.IsPathRooted(dsb.DataSource))
        dsb.DataSource = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, dsb.DataSource));
    connectionString = dsb.ToString();
}
builder.Services.AddDbContext<AppDbContext>(options =>
{
    options.UseSqlite(connectionString);
});

// CollectionStatus enum을 JSON에서 문자열("Available")로 직렬화
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

// Video ID Source
builder.Services.AddOptions<VideoSourceOptions>()
    .BindConfiguration(VideoSourceOptions.SectionName)
    .Validate(o => o.Type is not null, "VideoSource:Type(cargo | text)이 설정되지 않았습니다.")
    .Validate(o => !string.IsNullOrWhiteSpace(o.Url), "VideoSource:Url이 설정되지 않았습니다.")
    .Validate(o => o.Type != VideoSourceType.Cargo || CargoVideoIdSource.ValidateUrl(o.Url) is null,
        "VideoSource:Url이 올바른 cargoquery URL이 아닙니다 (action=cargoquery, fields= 필요).")
    .ValidateOnStart();
builder.Services.AddHttpClient<CargoVideoIdSource>();
builder.Services.AddHttpClient<HttpVideoIdSource>();
builder.Services.AddScoped<IVideoIdSource>(sp =>
    sp.GetRequiredService<IOptions<VideoSourceOptions>>().Value.Type switch
    {
        VideoSourceType.Cargo => sp.GetRequiredService<CargoVideoIdSource>(),
        VideoSourceType.Text => sp.GetRequiredService<HttpVideoIdSource>(),
        var type => throw new InvalidOperationException($"지원하지 않는 VideoSource:Type입니다: {type}")
    });

// YouTube Client
builder.Services.AddOptions<YouTubeOptions>()
    .BindConfiguration(YouTubeOptions.SectionName)
    .Validate(o => !string.IsNullOrWhiteSpace(o.ApiKey), "YouTube:ApiKey가 설정되지 않았습니다.")
    .ValidateOnStart();
builder.Services.AddSingleton<IYouTubeClient, YouTubeClient>();

// Collection services
builder.Services.AddScoped<RetryPolicy>();
builder.Services.AddScoped<VideoUpserter>();
builder.Services.AddScoped<ChannelUpserter>();
builder.Services.AddScoped<CollectionFetcher>();
builder.Services.AddScoped<CollectionApplier>();
builder.Services.AddScoped<CollectionService>();
builder.Services.AddOptions<CollectionOptions>()
    .BindConfiguration(CollectionOptions.SectionName)
    .Validate(o => o.MaxRunsPerDay >= 1, "Collection:MaxRunsPerDay는 1 이상이어야 합니다.")
    .Validate(o => o.RetryInterval > TimeSpan.Zero, "Collection:RetryInterval은 0보다 커야 합니다.")
    .Validate(o => o.SourceShrinkThreshold is > 0 and <= 1, "Collection:SourceShrinkThreshold는 0 초과 1 이하여야 합니다.")
    .ValidateOnStart();
builder.Services.AddHostedService<CollectionBackgroundService>();

// CORS - public API, allow all
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyMethod()
              .AllowAnyHeader();
    });
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

    await AppStartup.InitializeDatabaseAsync(connectionString, db, logger);

    // One-shot mode: run a single collection immediately and exit (no web host, no scheduler)
    if (AppStartup.IsCollectNowRequested(args))
    {
        logger.LogInformation("즉시 수집을 실행합니다 ({Arg})", AppStartup.CollectNowArg);
        try
        {
            var run = await scope.ServiceProvider.GetRequiredService<CollectionService>()
                .RunAsync(CollectionRunTrigger.Manual, AppStartup.IsAllowShrinkRequested(args));
            if (run?.Status == CollectionRunStatus.Aborted)
                Environment.ExitCode = 1;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "즉시 수집이 실패했습니다");
            Environment.ExitCode = 1;
        }
        return;
    }
}

app.UseCors();

// Map endpoints
app.MapVideoEndpoints();
app.MapChannelEndpoints();
app.MapCollectionEndpoints();

app.Run();

// 통합 테스트(WebApplicationFactory)에서 참조
public partial class Program;
