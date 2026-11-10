using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.YouTube;
using YoutubeStatKeeper.Service.Workers;
using YoutubeStatKeeper.Service.Workers.Collection;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

/// <summary>
/// <see cref="VideoWriter"/>의 추가·갱신, 상태 전이, 이력 기록을 검증하는 테스트입니다.
/// </summary>
public class VideoWriterTests : IDisposable
{
    // 테스트마다 새로 만드는 임시 데이터베이스
    private readonly TestDatabase database = new();

    /// <summary>
    /// 메타데이터를 모두 채운 기준 영상 데이터를 만듭니다.
    /// </summary>
    /// <returns>영상 데이터.</returns>
    private static VideoDto BaseVideoDto() => new(
        VideoId: "vid1",
        Metadata: new VideoMetadata(
            Title: "Title",
            ChannelId: "ch1",
            ChannelTitle: "Chan",
            PublishedAt: new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            DurationSeconds: 100,
            Tags: "a,b",
            Description: "desc",
            CategoryId: "10"),
        ViewCount: 1,
        LikeCount: 2,
        CommentCount: 3);

    /// <summary>
    /// 스키마를 만들고 오늘 날짜의 Running run을 저장합니다.
    /// </summary>
    /// <param name="dbContext">DB 컨텍스트.</param>
    /// <returns>저장한 run.</returns>
    private static async Task<CollectionRun> SeedRunAsync(AppDbContext dbContext)
    {
        await dbContext.Database.MigrateAsync();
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
    /// 메타데이터가 같으면 이력을 더하지 않고 통계만 갱신하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task UpsertAsync_SameMetadata_DoesNotAppendHistory()
    {
        // Arrange
        // 영상을 한 번 반영해 둡니다.
        await using AppDbContext dbContext = database.CreateContext();
        CollectionRun run = await SeedRunAsync(dbContext);
        var writer = new VideoWriter(dbContext, TimeProvider.System);
        await writer.UpsertAsync([BaseVideoDto()], run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Act
        // 조회수만 바꿔 다시 반영합니다.
        UpsertResult second = await writer.UpsertAsync([BaseVideoDto() with { ViewCount = 999 }], run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Assert
        // 변경으로 세지 않고, 이력은 하나, 통계는 새 값이어야 합니다.
        await Assert.That(second).IsEqualTo(new UpsertResult(NewCount: 0, MetadataChangeCount: 0));
        await Assert.That(await dbContext.VideoMetadataHistories.CountAsync()).IsEqualTo(1);
        await Assert.That((await dbContext.VideoStatsDailies.SingleAsync()).ViewCount).IsEqualTo(999);
    }

    /// <summary>
    /// 메타데이터 필드 하나만 바뀌어도 변경으로 세고 이력을 더하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task UpsertAsync_AnyMetadataFieldChange_CountsAsChangeAndAppendsHistory()
    {
        // Arrange
        // 공개 상태가 public인 영상을 반영해 둡니다.
        await using AppDbContext dbContext = database.CreateContext();
        CollectionRun run = await SeedRunAsync(dbContext);
        var writer = new VideoWriter(dbContext, TimeProvider.System);
        VideoDto dto = BaseVideoDto();
        UpsertResult first = await writer.UpsertAsync(
            [dto with { Metadata = dto.Metadata with { PrivacyStatus = "public" } }], run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Act
        // 공개 상태만 unlisted로 바꿔 다시 반영합니다.
        UpsertResult second = await writer.UpsertAsync(
            [dto with { Metadata = dto.Metadata with { PrivacyStatus = "unlisted" } }], run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Assert
        // 처음엔 추가, 다음엔 변경으로 세고, 이력 두 개와 최신 값이 남아야 합니다.
        await Assert.That(first.NewCount).IsEqualTo(1);
        await Assert.That(second).IsEqualTo(new UpsertResult(NewCount: 0, MetadataChangeCount: 1));
        await using AppDbContext verifyContext = database.CreateContext();
        List<VideoMetadataHistory> history = await verifyContext.VideoMetadataHistories.OrderBy(h => h.Id).ToListAsync();
        await Assert.That(history.Count).IsEqualTo(2);
        await Assert.That(history[1].Metadata.PrivacyStatus).IsEqualTo("unlisted");
        await Assert.That((await verifyContext.Videos.SingleAsync()).Metadata.PrivacyStatus).IsEqualTo("unlisted");
    }

    /// <summary>
    /// 상태 전이를 되풀이해도 바뀔 때마다 한 번씩만 이력을 남기는지 확인합니다.
    /// </summary>
    [Test]
    public async Task TransitionAsync_ThenUpsert_RecordsEachStatusChangeOnce()
    {
        // Arrange
        // 영상을 반영해 둡니다.
        await using AppDbContext dbContext = database.CreateContext();
        CollectionRun run = await SeedRunAsync(dbContext);
        var writer = new VideoWriter(dbContext, TimeProvider.System);
        await writer.UpsertAsync([BaseVideoDto()], run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Act
        // 이용 불가로 두 번 바꾼 뒤 다시 반영합니다.
        int first = await writer.TransitionAsync(["vid1"], CollectionStatus.Unavailable, run, CancellationToken.None);
        await dbContext.SaveChangesAsync();
        int repeated = await writer.TransitionAsync(["vid1"], CollectionStatus.Unavailable, run, CancellationToken.None);
        await dbContext.SaveChangesAsync();
        await writer.UpsertAsync([BaseVideoDto()], run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Assert
        // 두 번째 전이는 세지 않고, 이력은 Available → Unavailable → Available이어야 합니다.
        await Assert.That(first).IsEqualTo(1);
        await Assert.That(repeated).IsEqualTo(0);
        await using AppDbContext verifyContext = database.CreateContext();
        List<CollectionStatus> statuses = await verifyContext.VideoStatusHistories.OrderBy(h => h.Id).Select(h => h.Status).ToListAsync();
        await Assert.That(statuses).IsEquivalentTo(
            new[] { CollectionStatus.Available, CollectionStatus.Unavailable, CollectionStatus.Available });
        await Assert.That((await verifyContext.Videos.SingleAsync()).Status).IsEqualTo(CollectionStatus.Available);
    }

    /// <summary>
    /// 추적 목록 밖의 영상만 추적 제외로 바꾸는지 확인합니다.
    /// </summary>
    [Test]
    public async Task UntrackAllExceptAsync_TrackedSet_MarksOnlyVideosOutsideIt()
    {
        // Arrange
        // 영상 두 개를 반영해 둡니다.
        await using AppDbContext dbContext = database.CreateContext();
        CollectionRun run = await SeedRunAsync(dbContext);
        var writer = new VideoWriter(dbContext, TimeProvider.System);
        await writer.UpsertAsync(
            [BaseVideoDto(), BaseVideoDto() with { VideoId = "vid2" }], run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Act
        // vid1만 추적합니다.
        int untracked = await writer.UntrackAllExceptAsync(new HashSet<string> { "vid1" }, run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Assert
        // vid2만 추적 제외여야 합니다.
        await Assert.That(untracked).IsEqualTo(1);
        await using AppDbContext verifyContext = database.CreateContext();
        await Assert.That((await verifyContext.Videos.SingleAsync(v => v.VideoId == "vid1")).Status).IsEqualTo(CollectionStatus.Available);
        await Assert.That((await verifyContext.Videos.SingleAsync(v => v.VideoId == "vid2")).Status).IsEqualTo(CollectionStatus.Untracked);
    }

    /// <summary>
    /// 테스트 프레임워크가 테스트를 마친 뒤 호출하며, 여기서는 임시 데이터베이스를 지웁니다.
    /// </summary>
    public void Dispose()
    {
        database.Dispose();
    }
}
