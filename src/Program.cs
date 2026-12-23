using YoutubeStatKeeper.Service;
using YoutubeStatKeeper.Service.Data;
using YoutubeStatKeeper.Service.Endpoints;
using YoutubeStatKeeper.Service.Pipeline;

// 앱 빌더를 만들고 연결 문자열을 ContentRoot 기준으로 풉니다.
WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
string connectionString = AppStartup.ResolveConnectionString(
    builder.Configuration.GetConnectionString("Default"), builder.Environment.ContentRootPath);

// 서비스를 등록합니다.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddDatabase(connectionString);
builder.Services.AddApiJson();
builder.Services.AddApiDocs();
builder.Services.AddVideoSource();
builder.Services.AddYouTubeClient();
builder.Services.AddRunPipeline();

// 공개 API이므로 모든 출처를 허용합니다.
builder.Services.AddCors(options =>
    options.AddDefaultPolicy(policy => policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader()));

WebApplication app = builder.Build();

// DB를 초기화하고, 즉시 수집 모드면 한 번 수집하고 끝냅니다.
using (IServiceScope scope = app.Services.CreateScope())
{
    IServiceProvider services = scope.ServiceProvider;
    var logger = services.GetRequiredService<ILogger<Program>>();

    await AppStartup.InitializeDatabaseAsync(connectionString, services.GetRequiredService<AppDbContext>(), logger);

    // 즉시 수집 모드: 웹 호스트와 스케줄러 없이 한 번 수집하고 종료합니다.
    if (AppStartup.IsCollectNowRequested(args))
    {
        Environment.ExitCode = await AppStartup.CollectNowAsync(
            services.GetRequiredService<RunPipeline>(), AppStartup.IsAllowShrinkRequested(args), logger);
        return;
    }

    // 상주 서비스로 기동할 때만 이전 프로세스가 남긴 Running run을 정리합니다.
    // 즉시 수집 분기보다 뒤에 둡니다. 즉시 수집이 정리하면 실행 중인 서비스의 run을 끊고 동시에 수집하게 됩니다.
    await services.GetRequiredService<RunStore>().FailInterruptedAsync(CancellationToken.None);
}

// CORS 미들웨어를 겁니다.
app.UseCors();

// API 엔드포인트를 연결합니다.
app.MapVideoEndpoints();
app.MapChannelEndpoints();
app.MapRunEndpoints();
app.MapChangeEndpoints();
app.MapViewGrowthEndpoints();
app.MapMilestoneEndpoints();

// API 문서와 화면을 연결합니다. 공개 API이고 읽기만 하므로 운영 환경에서도 엽니다.
app.MapApiDocs();

// 웹 호스트를 실행합니다.
app.Run();

/// <summary>
/// 최상위 문으로 만든 앱 진입점입니다. 통합 테스트(WebApplicationFactory)에서 참조합니다.
/// </summary>
public partial class Program;
