using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Service;
using YoutubeStatKeeper.Service.Endpoints;
using YoutubeStatKeeper.Service.Workers.Collection;

var builder = WebApplication.CreateBuilder(args);

var connectionString = AppStartup.ResolveConnectionString(
    builder.Configuration.GetConnectionString("Default"), builder.Environment.ContentRootPath);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddDatabase(connectionString);
builder.Services.AddApiJson();
builder.Services.AddVideoSource();
builder.Services.AddYouTubeClient();
builder.Services.AddCollection();

// 공개 API이므로 모든 출처를 허용한다.
builder.Services.AddCors(options =>
    options.AddDefaultPolicy(policy => policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader()));

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    var logger = services.GetRequiredService<ILogger<Program>>();

    await AppStartup.InitializeDatabaseAsync(
        connectionString, services.GetRequiredService<AppDbContext>(), services.GetRequiredService<TimeProvider>(), logger);

    // 즉시 수집 모드: 웹 호스트와 스케줄러 없이 한 번 수집하고 종료한다.
    if (AppStartup.IsCollectNowRequested(args))
    {
        Environment.ExitCode = await AppStartup.CollectNowAsync(
            services.GetRequiredService<CollectionService>(), AppStartup.IsAllowShrinkRequested(args), logger);
        return;
    }
}

app.UseCors();

app.MapVideoEndpoints();
app.MapChannelEndpoints();
app.MapCollectionEndpoints();

app.Run();

// 통합 테스트(WebApplicationFactory)에서 참조
public partial class Program;
