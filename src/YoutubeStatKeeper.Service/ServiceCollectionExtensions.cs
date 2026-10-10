using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.VideoSource;
using YoutubeStatKeeper.Core.YouTube;
using YoutubeStatKeeper.Service.Workers;
using YoutubeStatKeeper.Service.Workers.Collection;

namespace YoutubeStatKeeper.Service;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddDatabase(this IServiceCollection services, string connectionString) =>
        services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));

    // CollectionStatus 등 enum을 JSON에서 문자열("Available")로 직렬화
    public static IServiceCollection AddApiJson(this IServiceCollection services) =>
        services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

    public static IServiceCollection AddVideoSource(this IServiceCollection services)
    {
        services.AddOptions<VideoSourceOptions>()
            .BindConfiguration(VideoSourceOptions.SectionName)
            .Validate(o => o.Type is not null, "VideoSource:Type(cargo | text)이 설정되지 않았습니다.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.Url), "VideoSource:Url이 설정되지 않았습니다.")
            .Validate(o => o.Type != VideoSourceType.Cargo || CargoVideoIdSource.ValidateUrl(o.Url) is null,
                "VideoSource:Url이 올바른 cargoquery URL이 아닙니다 (action=cargoquery, fields= 필요).")
            .ValidateOnStart();

        services.AddHttpClient<CargoVideoIdSource>();
        services.AddHttpClient<TextVideoIdSource>();
        services.AddScoped<IVideoIdSource>(sp =>
            sp.GetRequiredService<IOptions<VideoSourceOptions>>().Value.Type switch
            {
                VideoSourceType.Cargo => sp.GetRequiredService<CargoVideoIdSource>(),
                VideoSourceType.Text => sp.GetRequiredService<TextVideoIdSource>(),
                var type => throw new InvalidOperationException($"지원하지 않는 VideoSource:Type입니다: {type}")
            });
        return services;
    }

    public static IServiceCollection AddYouTubeClient(this IServiceCollection services)
    {
        services.AddOptions<YouTubeOptions>()
            .BindConfiguration(YouTubeOptions.SectionName)
            .Validate(o => !string.IsNullOrWhiteSpace(o.ApiKey), "YouTube:ApiKey가 설정되지 않았습니다.")
            .ValidateOnStart();

        services.AddSingleton<IYouTubeClient, YouTubeClient>();
        return services;
    }

    public static IServiceCollection AddCollection(this IServiceCollection services)
    {
        services.AddOptions<CollectionOptions>()
            .BindConfiguration(CollectionOptions.SectionName)
            .Validate(o => o.MaxRunsPerDay >= 1, "Collection:MaxRunsPerDay는 1 이상이어야 합니다.")
            .Validate(o => o.RetryInterval > TimeSpan.Zero, "Collection:RetryInterval은 0보다 커야 합니다.")
            .Validate(o => o.SourceShrinkThreshold is > 0 and <= 1, "Collection:SourceShrinkThreshold는 0 초과 1 이하여야 합니다.")
            .ValidateOnStart();

        services.AddScoped<RetryPolicy>();
        services.AddScoped<VideoWriter>();
        services.AddScoped<ChannelWriter>();
        services.AddScoped<CollectionFetcher>();
        services.AddScoped<CollectionApplier>();
        services.AddScoped<CollectionService>();
        services.AddHostedService<CollectionBackgroundService>();
        return services;
    }
}
