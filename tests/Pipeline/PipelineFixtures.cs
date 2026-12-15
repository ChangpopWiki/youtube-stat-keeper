using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using YoutubeStatKeeper.Service;
using YoutubeStatKeeper.Service.Data;
using YoutubeStatKeeper.Service.Models;
using YoutubeStatKeeper.Service.Pipeline;
using YoutubeStatKeeper.Service.VideoSource;
using YoutubeStatKeeper.Service.YouTube;

namespace YoutubeStatKeeper.Tests.Pipeline;

/// <summary>
/// 수집 계층 테스트가 함께 쓰는 DTO, 대역, 서비스 조립 도우미입니다.
/// </summary>
internal static class PipelineFixtures
{
    // 테스트 데이터의 게시 시각
    private static readonly DateTime PublishedAt = new(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// API가 반환했다고 칠 영상 데이터를 만듭니다.
    /// </summary>
    /// <param name="id">영상 ID.</param>
    /// <param name="channelId">영상을 올린 채널 ID.</param>
    /// <returns>영상 데이터.</returns>
    public static VideoDto Video(string id, string channelId = "ch1") => new(
        VideoId: id,
        Metadata: new VideoMetadata(
            Title: $"Title {id}",
            ChannelId: channelId,
            ChannelTitle: "Chan",
            PublishedAt: PublishedAt,
            DurationSeconds: 100,
            Tags: null,
            Description: null,
            CategoryId: null),
        ViewCount: 1,
        LikeCount: 2,
        CommentCount: 3);

    /// <summary>
    /// API가 반환했다고 칠 채널 데이터를 만듭니다.
    /// </summary>
    /// <param name="id">채널 ID.</param>
    /// <returns>채널 데이터.</returns>
    public static ChannelDto Channel(string id) => new(
        ChannelId: id,
        Metadata: new ChannelMetadata(
            Title: $"Title {id}",
            Description: null,
            CustomUrl: null,
            PublishedAt: PublishedAt),
        SubscriberCount: 10,
        ViewCount: 20,
        VideoCount: 1);

    /// <summary>
    /// 주어진 ID를 돌려주는 영상 ID 소스 대역을 만듭니다.
    /// </summary>
    /// <param name="ids">소스가 돌려줄 영상 ID.</param>
    /// <returns>영상 ID 소스 대역.</returns>
    public static IVideoIdSource SourceOf(params IEnumerable<string> ids)
    {
        var source = Substitute.For<IVideoIdSource>();
        source.GetTrackedVideoIdsAsync(Arg.Any<CancellationToken>()).Returns(ids.ToList());
        return source;
    }

    /// <summary>
    /// 요청받은 영상과 채널을 모두 돌려주는 YouTube 클라이언트 대역을 만듭니다.
    /// </summary>
    /// <param name="channelOf">영상 ID로 채널 ID를 정하는 함수. 없으면 모두 ch1입니다.</param>
    /// <returns>YouTube 클라이언트 대역.</returns>
    public static IYouTubeClient YouTubeReturningAll(Func<string, string>? channelOf = null)
    {
        channelOf ??= _ => "ch1";
        var youTube = Substitute.For<IYouTubeClient>();
        youTube.GetVideosAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<IReadOnlyList<string>>().Select(id => Video(id, channelOf(id))).ToList());
        youTube.GetChannelsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<IReadOnlyList<string>>().Select(Channel).ToList());
        return youTube;
    }

    /// <summary>
    /// 스키마를 만들고(이미 있으면 그대로 두고) 오늘 날짜의 Running run을 저장합니다.
    /// </summary>
    /// <param name="dbContext">DB 컨텍스트.</param>
    /// <returns>저장한 run.</returns>
    public static async Task<Run> SeedRunningRunAsync(AppDbContext dbContext)
    {
        // 스키마를 맞춥니다.
        await dbContext.Database.MigrateAsync();

        // run을 저장합니다.
        var run = new Run
        {
            SnapshotDate = KstDate.DateOf(DateTime.UtcNow),
            Trigger = RunTrigger.Manual,
            Status = RunStatus.Running,
            StartedAt = DateTime.UtcNow
        };
        dbContext.Runs.Add(run);
        await dbContext.SaveChangesAsync();
        return run;
    }

    /// <summary>
    /// 새 run을 시작해 대상을 반영하고 저장한 뒤 그 run을 성공으로 끝냅니다.
    /// 실행 중인 run은 하나만 둘 수 있으므로, 다음 run을 시작하기 전에 끝내 둡니다.
    /// </summary>
    /// <typeparam name="TEntity">대상의 현재 상태 행.</typeparam>
    /// <typeparam name="TDto">API가 반환한 대상 데이터.</typeparam>
    /// <typeparam name="TMetadata">대상의 메타데이터.</typeparam>
    /// <param name="dbContext">DB 컨텍스트. 기록기와 같은 컨텍스트여야 합니다.</param>
    /// <param name="writer">기록기.</param>
    /// <param name="dtos">반영할 대상.</param>
    /// <returns>반영 결과.</returns>
    public static async Task<UpsertResult> UpsertInNewRunAsync<TEntity, TDto, TMetadata>(
        AppDbContext dbContext, TrackedWriter<TEntity, TDto, TMetadata> writer, params TDto[] dtos)
        where TEntity : class, ITrackedEntity<TMetadata>
        where TDto : IYouTubeResource<TMetadata>
        where TMetadata : notnull, IEquatable<TMetadata>
    {
        // 새 run에서 반영합니다.
        Run run = await SeedRunningRunAsync(dbContext);
        UpsertResult result = await writer.UpsertAsync(dtos, run, CancellationToken.None);

        // 다음 run을 시작할 수 있게 이번 run을 끝내고 저장합니다.
        run.Status = RunStatus.Succeeded;
        await dbContext.SaveChangesAsync();
        return result;
    }

    /// <summary>
    /// 주어진 DB 컨텍스트를 쓰는 run 저장소를 만듭니다.
    /// </summary>
    /// <param name="dbContext">run 저장소가 쓸 DB 컨텍스트.</param>
    /// <param name="time">시계. 없으면 시스템 시계입니다.</param>
    /// <returns>run 저장소.</returns>
    public static RunStore CreateRunStore(AppDbContext dbContext, TimeProvider? time = null) =>
        new(dbContext, time ?? TimeProvider.System, NullLogger<RunStore>.Instance);

    /// <summary>
    /// 실제 run 저장소·기록기·반영기를 쓰는 수집 서비스를 조립합니다.
    /// </summary>
    /// <param name="dbContext">서비스가 쓸 DB 컨텍스트.</param>
    /// <param name="source">영상 ID 소스.</param>
    /// <param name="youTube">YouTube 클라이언트.</param>
    /// <param name="options">수집 설정. 없으면 기본값입니다.</param>
    /// <param name="time">시계. 없으면 시스템 시계입니다.</param>
    /// <returns>수집 서비스.</returns>
    public static RunPipeline CreateService(
        AppDbContext dbContext,
        IVideoIdSource source,
        IYouTubeClient youTube,
        CollectionOptions? options = null,
        TimeProvider? time = null)
    {
        time ??= TimeProvider.System;
        RunStore runStore = CreateRunStore(dbContext, time);
        var retryPolicy = new RetryPolicy(time, NullLogger<RetryPolicy>.Instance);
        var fetcher = new Fetcher(source, youTube, retryPolicy, NullLogger<Fetcher>.Instance);
        var applier = new Applier(
            dbContext, new VideoWriter(dbContext, time), new ChannelWriter(dbContext, time), runStore,
            NullLogger<Applier>.Instance);
        return new RunPipeline(
            runStore,
            fetcher,
            applier,
            Options.Create(options ?? new CollectionOptions()),
            time,
            NullLogger<RunPipeline>.Instance);
    }
}
