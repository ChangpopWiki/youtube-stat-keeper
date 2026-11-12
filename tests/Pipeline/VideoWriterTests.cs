using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Service.Data;
using YoutubeStatKeeper.Service.Models;
using YoutubeStatKeeper.Service.Pipeline;
using YoutubeStatKeeper.Service.YouTube;
using static YoutubeStatKeeper.Tests.Pipeline.PipelineFixtures;

namespace YoutubeStatKeeper.Tests.Pipeline;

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
    /// 메타데이터가 같으면 이력을 더하지 않고 통계만 갱신하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task UpsertAsync_SameMetadata_DoesNotAppendHistory()
    {
        // Arrange
        // 영상을 한 번 반영해 둡니다.
        await using AppDbContext dbContext = database.CreateContext();
        Run run = await SeedRunningRunAsync(dbContext);
        var writer = new VideoWriter(dbContext, TimeProvider.System);
        await writer.UpsertAsync([BaseVideoDto()], run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Act
        // 조회수만 바꿔 다시 반영합니다.
        UpsertResult second = await writer.UpsertAsync([BaseVideoDto() with { ViewCount = 999 }], run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Assert
        // 변경으로 세지 않고, 이력은 하나, 통계는 새 값이어야 합니다.
        await Assert.That(second).IsEqualTo(new UpsertResult(NewCount: 0, MetadataChangeCount: 0, RemovedStatsCount: 0));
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
        Run run = await SeedRunningRunAsync(dbContext);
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
        await Assert.That(second).IsEqualTo(new UpsertResult(NewCount: 0, MetadataChangeCount: 1, RemovedStatsCount: 0));
        await using AppDbContext verifyContext = database.CreateContext();
        List<VideoMetadataHistory> history = await verifyContext.VideoMetadataHistories.OrderBy(h => h.Id).ToListAsync();
        await Assert.That(history.Count).IsEqualTo(2);
        await Assert.That(history[1].Metadata.PrivacyStatus).IsEqualTo("unlisted");
        await Assert.That((await verifyContext.Videos.SingleAsync()).Metadata.PrivacyStatus).IsEqualTo("unlisted");
    }

    /// <summary>
    /// 같은 상태를 되풀이해 정해도 바뀔 때마다 한 번씩만 이력을 남기는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ApplyStatusesAsync_RepeatedAndRestored_RecordsEachStatusChangeOnce()
    {
        // Arrange
        // 영상을 반영해 둡니다.
        await using AppDbContext dbContext = database.CreateContext();
        Run run = await SeedRunningRunAsync(dbContext);
        var writer = new VideoWriter(dbContext, TimeProvider.System);
        await writer.UpsertAsync([BaseVideoDto()], run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Act
        // 이용 불가로 두 번 정한 뒤 다시 이용 가능으로 정합니다.
        StatusChanges first = await writer.ApplyStatusesAsync(
            new Dictionary<string, TrackingStatus> { ["vid1"] = TrackingStatus.Unavailable }, run, CancellationToken.None);
        await dbContext.SaveChangesAsync();
        StatusChanges repeated = await writer.ApplyStatusesAsync(
            new Dictionary<string, TrackingStatus> { ["vid1"] = TrackingStatus.Unavailable }, run, CancellationToken.None);
        await dbContext.SaveChangesAsync();
        await writer.ApplyStatusesAsync(
            new Dictionary<string, TrackingStatus> { ["vid1"] = TrackingStatus.Available }, run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Assert
        // 두 번째 전이는 세지 않고, 이력은 Available → Unavailable → Available이어야 합니다.
        await Assert.That(first.UnavailableCount).IsEqualTo(1);
        await Assert.That(repeated.UnavailableCount).IsEqualTo(0);
        await using AppDbContext verifyContext = database.CreateContext();
        List<TrackingStatus> statuses = await verifyContext.VideoStatusHistories
            .OrderBy(h => h.Id)
            .Select(h => h.Status)
            .ToListAsync();
        await Assert.That(statuses).IsEquivalentTo(
            new[] { TrackingStatus.Available, TrackingStatus.Unavailable, TrackingStatus.Available });
        await Assert.That((await verifyContext.Videos.SingleAsync()).Status).IsEqualTo(TrackingStatus.Available);
    }

    /// <summary>
    /// 상태가 정해지지 않은 영상만 추적 제외로 바꾸는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ApplyStatusesAsync_IdWithoutStatus_MarksItUntracked()
    {
        // Arrange
        // 영상 두 개를 반영해 둡니다.
        await using AppDbContext dbContext = database.CreateContext();
        Run run = await SeedRunningRunAsync(dbContext);
        var writer = new VideoWriter(dbContext, TimeProvider.System);
        await writer.UpsertAsync(
            [BaseVideoDto(), BaseVideoDto() with { VideoId = "vid2" }], run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Act
        // vid1의 상태만 정합니다.
        StatusChanges changes = await writer.ApplyStatusesAsync(
            new Dictionary<string, TrackingStatus> { ["vid1"] = TrackingStatus.Available }, run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Assert
        // vid2만 추적 제외여야 합니다.
        await Assert.That(changes.UntrackedCount).IsEqualTo(1);
        await using AppDbContext verifyContext = database.CreateContext();
        await Assert.That((await verifyContext.Videos.SingleAsync(v => v.VideoId == "vid1")).Status)
            .IsEqualTo(TrackingStatus.Available);
        await Assert.That((await verifyContext.Videos.SingleAsync(v => v.VideoId == "vid2")).Status)
            .IsEqualTo(TrackingStatus.Untracked);
    }

    /// <summary>
    /// 상태 적용을 반영보다 먼저 해도, 저장하지 않고 이어서 해도 같은 결과가 나오는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ApplyStatusesAsync_BeforeUpsertWithoutSaving_SameResultAsAfter()
    {
        // Arrange
        // 이용 불가인 기존 영상 vid1을 만들어 둡니다. vid2는 아직 없습니다.
        await using AppDbContext dbContext = database.CreateContext();
        Run run = await SeedRunningRunAsync(dbContext);
        var writer = new VideoWriter(dbContext, TimeProvider.System);
        await writer.UpsertAsync([BaseVideoDto()], run, CancellationToken.None);
        await dbContext.SaveChangesAsync();
        await writer.ApplyStatusesAsync(
            new Dictionary<string, TrackingStatus> { ["vid1"] = TrackingStatus.Unavailable }, run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Act
        // 두 영상의 상태를 먼저 정하고, 저장하지 않은 채 반영한 뒤 한 번에 저장합니다.
        var statuses = new Dictionary<string, TrackingStatus>
        {
            ["vid1"] = TrackingStatus.Available,
            ["vid2"] = TrackingStatus.Available
        };
        await writer.ApplyStatusesAsync(statuses, run, CancellationToken.None);
        await writer.UpsertAsync([BaseVideoDto(), BaseVideoDto() with { VideoId = "vid2" }], run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Assert
        // vid1은 Available로 돌아온 이력이, vid2는 추가될 때의 Available 이력 하나만 있어야 합니다.
        await using AppDbContext verifyContext = database.CreateContext();
        List<TrackingStatus> vid1History = await verifyContext.VideoStatusHistories
            .Where(h => h.VideoId == "vid1")
            .OrderBy(h => h.Id)
            .Select(h => h.Status)
            .ToListAsync();
        List<TrackingStatus> vid2History = await verifyContext.VideoStatusHistories
            .Where(h => h.VideoId == "vid2")
            .Select(h => h.Status)
            .ToListAsync();
        await Assert.That(vid1History).IsEquivalentTo(
            new[] { TrackingStatus.Available, TrackingStatus.Unavailable, TrackingStatus.Available });
        await Assert.That(vid2History).IsEquivalentTo(new[] { TrackingStatus.Available });
        await Assert.That(await verifyContext.Videos.CountAsync(v => v.Status == TrackingStatus.Available)).IsEqualTo(2);
    }

    /// <summary>
    /// 테스트 프레임워크가 테스트를 마친 뒤 호출하며, 여기서는 임시 데이터베이스를 지웁니다.
    /// </summary>
    public void Dispose()
    {
        database.Dispose();
    }
}
