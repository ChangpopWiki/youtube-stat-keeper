using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using YoutubeStatKeeper.Service.Data;
using YoutubeStatKeeper.Service.Pipeline;
using YoutubeStatKeeper.Service.VideoSource;
using YoutubeStatKeeper.Service.Workers;
using YoutubeStatKeeper.Service.YouTube;

namespace YoutubeStatKeeper.Service;

/// <summary>
/// 앱의 서비스를 기능별로 등록하는 DI 확장 메서드 모음입니다.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// SQLite를 쓰는 <see cref="AppDbContext"/>를 등록합니다.
    /// </summary>
    /// <param name="services">서비스 컬렉션.</param>
    /// <param name="connectionString">해석을 마친 연결 문자열.</param>
    /// <returns>같은 서비스 컬렉션.</returns>
    public static IServiceCollection AddDatabase(this IServiceCollection services, string connectionString) =>
        services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));

    /// <summary>
    /// API JSON이 TrackingStatus 등 enum을 문자열("Available")로, 숫자를 숫자로만 다루게 합니다.
    /// </summary>
    /// <param name="services">서비스 컬렉션.</param>
    /// <returns>같은 서비스 컬렉션.</returns>
    public static IServiceCollection AddApiJson(this IServiceCollection services) =>
        services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());

            // 기본값은 문자열로 적은 숫자도 읽으므로, API 문서에 숫자의 형식이 "숫자 또는 문자열"로 나옵니다.
            options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
        });

    /// <summary>
    /// 소스 설정을 검증하고, 설정된 종류의 영상 ID 소스를 등록합니다.
    /// </summary>
    /// <param name="services">서비스 컬렉션.</param>
    /// <returns>같은 서비스 컬렉션.</returns>
    public static IServiceCollection AddVideoSource(this IServiceCollection services)
    {
        // 설정을 읽고 기동 시 검증합니다.
        services.AddOptions<VideoSourceOptions>()
            .BindConfiguration(VideoSourceOptions.SectionName)
            .Validate(options => options.Type is not null, "VideoSource:Type(cargo | text)이 설정되지 않았습니다.")
            .Validate(options => string.IsNullOrWhiteSpace(options.Url) is false, "VideoSource:Url이 설정되지 않았습니다.")
            .Validate(options => options.Type != VideoSourceType.Cargo || CargoVideoIdSource.ValidateUrl(options.Url) is null,
                "VideoSource:Url이 올바른 cargoquery URL이 아닙니다 (action=cargoquery, fields= 필요).")
            .ValidateOnStart();

        // 소스별 HTTP 클라이언트를 등록하고, 설정된 종류에 맞는 소스를 고릅니다.
        services.AddHttpClient<CargoVideoIdSource>();
        services.AddHttpClient<TextVideoIdSource>();
        services.AddScoped<IVideoIdSource>(serviceProvider =>
            serviceProvider.GetRequiredService<IOptions<VideoSourceOptions>>().Value.Type switch
            {
                VideoSourceType.Cargo => serviceProvider.GetRequiredService<CargoVideoIdSource>(),
                VideoSourceType.Text => serviceProvider.GetRequiredService<TextVideoIdSource>(),
                var type => throw new InvalidOperationException($"지원하지 않는 VideoSource:Type입니다: {type}")
            });
        return services;
    }

    /// <summary>
    /// API 키 설정을 검증하고 YouTube 클라이언트를 등록합니다.
    /// </summary>
    /// <param name="services">서비스 컬렉션.</param>
    /// <returns>같은 서비스 컬렉션.</returns>
    public static IServiceCollection AddYouTubeClient(this IServiceCollection services)
    {
        // 설정을 읽고 기동 시 검증합니다.
        services.AddOptions<YouTubeOptions>()
            .BindConfiguration(YouTubeOptions.SectionName)
            .Validate(options => string.IsNullOrWhiteSpace(options.ApiKey) is false, "YouTube:ApiKey가 설정되지 않았습니다.")
            .ValidateOnStart();

        // 클라이언트는 하나를 공유합니다.
        services.AddSingleton<IYouTubeClient, YouTubeClient>();
        return services;
    }

    /// <summary>
    /// 수집 설정을 검증하고, 수집 계층과 상주 스케줄러를 등록합니다.
    /// </summary>
    /// <param name="services">서비스 컬렉션.</param>
    /// <returns>같은 서비스 컬렉션.</returns>
    public static IServiceCollection AddRunPipeline(this IServiceCollection services)
    {
        // 설정을 읽고 기동 시 검증합니다. 뜻이 바뀐 옛 키가 남아 있으면 조용히 무시되지 않도록 실패시킵니다.
        services.AddOptions<CollectionOptions>()
            .BindConfiguration(CollectionOptions.SectionName)
            .Validate<IConfiguration>(
                (_, configuration) => configuration[$"{CollectionOptions.SectionName}:MaxRunsPerDay"] is null,
                "Collection:MaxRunsPerDay는 Collection:MaxRunsPerSchedule(예정 시각 하나당 자동 실행 횟수)로 바뀌었습니다.")
            .Validate(options => options.Interval > TimeSpan.Zero, "Collection:Interval은 0보다 커야 합니다.")
            .Validate(options => options.MaxRunsPerSchedule >= 1, "Collection:MaxRunsPerSchedule은 1 이상이어야 합니다.")
            .Validate(options => options.RetryInterval > TimeSpan.Zero, "Collection:RetryInterval은 0보다 커야 합니다.")
            .Validate(options => options.SourceShrinkThreshold is > 0 and <= 1, "Collection:SourceShrinkThreshold는 0 초과 1 이하여야 합니다.")
            .ValidateOnStart();

        // 수집 계층은 run마다 DB 컨텍스트 범위를 따르게 등록하고, 상주 스케줄러를 붙입니다.
        services.AddScoped<RetryPolicy>();
        services.AddScoped<RunStore>();
        services.AddScoped<VideoWriter>();
        services.AddScoped<ChannelWriter>();
        services.AddScoped<Fetcher>();
        services.AddScoped<Applier>();
        services.AddScoped<RunPipeline>();
        services.AddHostedService<RunScheduler>();
        return services;
    }
}
