using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.VideoSource;
using YoutubeStatKeeper.Core.YouTube;
using YoutubeStatKeeper.Service.Workers;
using YoutubeStatKeeper.Service.Workers.Collection;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

/// <summary>
/// 수집 계층 테스트가 함께 쓰는 DTO, 대역, 서비스 조립 도우미입니다.
/// </summary>
internal static class CollectionFixtures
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
    public static async Task<CollectionRun> SeedRunningRunAsync(AppDbContext dbContext)
    {
        // 스키마를 맞춥니다.
        await dbContext.Database.MigrateAsync();

        // run을 저장합니다.
        var run = new CollectionRun
        {
            SnapshotDate = KstDate.DateOf(DateTime.UtcNow),
            Trigger = CollectionRunTrigger.Manual,
            Status = CollectionRunStatus.Running,
            StartedAt = DateTime.UtcNow
        };
        dbContext.CollectionRuns.Add(run);
        await dbContext.SaveChangesAsync();
        return run;
    }

    /// <summary>
    /// 주어진 DB 컨텍스트에 run을 기록하는 원장을 만듭니다.
    /// </summary>
    /// <param name="dbContext">원장이 쓸 DB 컨텍스트.</param>
    /// <param name="time">시계. 없으면 시스템 시계입니다.</param>
    /// <returns>run 원장.</returns>
    public static CollectionRunLedger CreateLedger(AppDbContext dbContext, TimeProvider? time = null) =>
        new(dbContext, time ?? TimeProvider.System, NullLogger<CollectionRunLedger>.Instance);

    /// <summary>
    /// 실제 원장·기록기·반영기를 쓰는 수집 서비스를 조립합니다.
    /// </summary>
    /// <param name="dbContext">서비스가 쓸 DB 컨텍스트.</param>
    /// <param name="source">영상 ID 소스.</param>
    /// <param name="youTube">YouTube 클라이언트.</param>
    /// <param name="options">수집 설정. 없으면 기본값입니다.</param>
    /// <param name="time">시계. 없으면 시스템 시계입니다.</param>
    /// <returns>수집 서비스.</returns>
    public static CollectionService CreateService(
        AppDbContext dbContext,
        IVideoIdSource source,
        IYouTubeClient youTube,
        CollectionOptions? options = null,
        TimeProvider? time = null)
    {
        time ??= TimeProvider.System;
        CollectionRunLedger ledger = CreateLedger(dbContext, time);
        var retryPolicy = new RetryPolicy(time, NullLogger<RetryPolicy>.Instance);
        var fetcher = new CollectionFetcher(source, youTube, retryPolicy, NullLogger<CollectionFetcher>.Instance);
        var applier = new CollectionApplier(
            dbContext, new VideoWriter(dbContext, time), new ChannelWriter(dbContext, time), ledger,
            NullLogger<CollectionApplier>.Instance);
        return new CollectionService(
            ledger,
            fetcher,
            applier,
            Options.Create(options ?? new CollectionOptions()),
            time,
            NullLogger<CollectionService>.Instance);
    }
}
