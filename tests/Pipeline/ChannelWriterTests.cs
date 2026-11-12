using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Service.Data;
using YoutubeStatKeeper.Service.Models;
using YoutubeStatKeeper.Service.Pipeline;
using YoutubeStatKeeper.Service.YouTube;
using static YoutubeStatKeeper.Tests.Pipeline.PipelineFixtures;

namespace YoutubeStatKeeper.Tests.Pipeline;

/// <summary>
/// <see cref="ChannelWriter"/>가 채널의 필드를 제자리에 옮기고, 영상과 같은 반영 규칙을 따르는지 검증하는 테스트입니다.
/// </summary>
public class ChannelWriterTests : IDisposable
{
    // 테스트마다 새로 만드는 임시 데이터베이스
    private readonly TestDatabase database = new();

    /// <summary>
    /// 메타데이터와 통계를 모두 채운 기준 채널 데이터를 만듭니다.
    /// </summary>
    /// <returns>채널 데이터.</returns>
    private static ChannelDto BaseChannelDto() => new(
        ChannelId: "ch1",
        Metadata: new ChannelMetadata(
            Title: "Chan",
            Description: "desc",
            CustomUrl: "@chan",
            PublishedAt: new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
        SubscriberCount: 10,
        ViewCount: 20,
        VideoCount: 30,
        HiddenSubscriberCount: true);

    /// <summary>
    /// 새 채널을 추가할 때 채널 행, 오늘자 통계, 첫 이력에 채널의 값을 제자리에 쓰는지 확인합니다.
    /// </summary>
    [Test]
    public async Task UpsertAsync_NewChannel_WritesChannelStatsAndFirstHistories()
    {
        // Arrange
        // 빈 스키마와 run을 준비합니다.
        await using AppDbContext dbContext = database.CreateContext();
        Run run = await SeedRunningRunAsync(dbContext);
        ChannelDto dto = BaseChannelDto();

        // Act
        // 채널을 반영합니다.
        var writer = new ChannelWriter(dbContext, TimeProvider.System);
        UpsertResult result = await writer.UpsertAsync([dto], run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Assert
        // 추가로 세고, 채널 행·통계 행·이력 행에 채널의 값이 들어가야 합니다.
        await Assert.That(result).IsEqualTo(new UpsertResult(NewCount: 1, MetadataChangeCount: 0, RemovedStatsCount: 0));
        await using AppDbContext verifyContext = database.CreateContext();
        Channel channel = await verifyContext.Channels.SingleAsync();
        await Assert.That(channel.ChannelId).IsEqualTo("ch1");
        await Assert.That(channel.Metadata).IsEqualTo(dto.Metadata);
        await Assert.That(channel.SubscriberCount).IsEqualTo(10);
        await Assert.That(channel.HiddenSubscriberCount).IsTrue();
        await Assert.That(channel.ViewCount).IsEqualTo(20);
        await Assert.That(channel.VideoCount).IsEqualTo(30);
        await Assert.That(channel.Status).IsEqualTo(TrackingStatus.Available);
        ChannelStatsDaily stats = await verifyContext.ChannelStatsDailies.SingleAsync();
        await Assert.That(stats.ChannelId).IsEqualTo("ch1");
        await Assert.That(stats.SnapshotDate).IsEqualTo(run.SnapshotDate);
        await Assert.That(stats.SubscriberCount).IsEqualTo(10);
        await Assert.That(stats.ViewCount).IsEqualTo(20);
        await Assert.That(stats.VideoCount).IsEqualTo(30);
        await Assert.That(stats.RunId).IsEqualTo(run.Id);
        ChannelMetadataHistory metadataHistory = await verifyContext.ChannelMetadataHistories.SingleAsync();
        await Assert.That(metadataHistory.ChannelId).IsEqualTo("ch1");
        await Assert.That(metadataHistory.Metadata).IsEqualTo(dto.Metadata);
        await Assert.That(metadataHistory.RecordedDate).IsEqualTo(run.SnapshotDate);
        await Assert.That(metadataHistory.RunId).IsEqualTo(run.Id);
        ChannelStatusHistory statusHistory = await verifyContext.ChannelStatusHistories.SingleAsync();
        await Assert.That(statusHistory.ChannelId).IsEqualTo("ch1");
        await Assert.That(statusHistory.Status).IsEqualTo(TrackingStatus.Available);
        await Assert.That(statusHistory.RecordedDate).IsEqualTo(run.SnapshotDate);
        await Assert.That(statusHistory.RunId).IsEqualTo(run.Id);
    }

    /// <summary>
    /// 메타데이터가 같으면 이력을 더하지 않고 통계만 갱신하며, 바뀌면 변경으로 세고 이력을 더하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task UpsertAsync_ExistingChannel_AppendsHistoryOnlyWhenMetadataChanges()
    {
        // Arrange
        // 채널을 한 번 반영해 둡니다.
        await using AppDbContext dbContext = database.CreateContext();
        Run run = await SeedRunningRunAsync(dbContext);
        var writer = new ChannelWriter(dbContext, TimeProvider.System);
        ChannelDto dto = BaseChannelDto();
        await writer.UpsertAsync([dto], run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Act
        // 구독자 수만 바꿔 반영한 뒤, 제목까지 바꿔 다시 반영합니다.
        UpsertResult statsOnly = await writer.UpsertAsync([dto with { SubscriberCount = 999 }], run, CancellationToken.None);
        await dbContext.SaveChangesAsync();
        UpsertResult renamed = await writer.UpsertAsync(
            [dto with { SubscriberCount = 999, Metadata = dto.Metadata with { Title = "Renamed" } }],
            run,
            CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Assert
        // 통계만 바뀐 반영은 변경으로 세지 않고, 제목이 바뀐 반영만 이력을 더해야 합니다.
        await Assert.That(statsOnly).IsEqualTo(new UpsertResult(NewCount: 0, MetadataChangeCount: 0, RemovedStatsCount: 0));
        await Assert.That(renamed).IsEqualTo(new UpsertResult(NewCount: 0, MetadataChangeCount: 1, RemovedStatsCount: 0));
        await using AppDbContext verifyContext = database.CreateContext();
        List<ChannelMetadataHistory> history = await verifyContext.ChannelMetadataHistories.OrderBy(h => h.Id).ToListAsync();
        await Assert.That(history.Count).IsEqualTo(2);
        await Assert.That(history[1].Metadata.Title).IsEqualTo("Renamed");
        await Assert.That((await verifyContext.Channels.SingleAsync()).Metadata.Title).IsEqualTo("Renamed");
        await Assert.That((await verifyContext.ChannelStatsDailies.SingleAsync()).SubscriberCount).IsEqualTo(999);
    }

    /// <summary>
    /// 같은 상태를 되풀이해 정해도 바뀔 때마다 한 번씩만 이력을 남기는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ApplyStatusesAsync_RepeatedAndRestored_RecordsEachStatusChangeOnce()
    {
        // Arrange
        // 채널을 반영해 둡니다.
        await using AppDbContext dbContext = database.CreateContext();
        Run run = await SeedRunningRunAsync(dbContext);
        var writer = new ChannelWriter(dbContext, TimeProvider.System);
        await writer.UpsertAsync([BaseChannelDto()], run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Act
        // 이용 불가로 두 번 정한 뒤 다시 이용 가능으로 정합니다.
        StatusChanges first = await writer.ApplyStatusesAsync(
            new Dictionary<string, TrackingStatus> { ["ch1"] = TrackingStatus.Unavailable }, run, CancellationToken.None);
        await dbContext.SaveChangesAsync();
        StatusChanges repeated = await writer.ApplyStatusesAsync(
            new Dictionary<string, TrackingStatus> { ["ch1"] = TrackingStatus.Unavailable }, run, CancellationToken.None);
        await dbContext.SaveChangesAsync();
        await writer.ApplyStatusesAsync(
            new Dictionary<string, TrackingStatus> { ["ch1"] = TrackingStatus.Available }, run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Assert
        // 두 번째 전이는 세지 않고, 이력은 Available → Unavailable → Available이어야 합니다.
        await Assert.That(first.UnavailableCount).IsEqualTo(1);
        await Assert.That(repeated.UnavailableCount).IsEqualTo(0);
        await using AppDbContext verifyContext = database.CreateContext();
        List<TrackingStatus> statuses = await verifyContext.ChannelStatusHistories
            .OrderBy(h => h.Id)
            .Select(h => h.Status)
            .ToListAsync();
        await Assert.That(statuses).IsEquivalentTo(
            new[] { TrackingStatus.Available, TrackingStatus.Unavailable, TrackingStatus.Available });
        await Assert.That((await verifyContext.Channels.SingleAsync()).Status).IsEqualTo(TrackingStatus.Available);
    }

    /// <summary>
    /// 상태가 정해지지 않은 채널만 추적 제외로 바꾸는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ApplyStatusesAsync_IdWithoutStatus_MarksItUntracked()
    {
        // Arrange
        // 채널 두 개를 반영해 둡니다.
        await using AppDbContext dbContext = database.CreateContext();
        Run run = await SeedRunningRunAsync(dbContext);
        var writer = new ChannelWriter(dbContext, TimeProvider.System);
        await writer.UpsertAsync(
            [BaseChannelDto(), BaseChannelDto() with { ChannelId = "ch2" }], run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Act
        // ch1의 상태만 정합니다.
        StatusChanges changes = await writer.ApplyStatusesAsync(
            new Dictionary<string, TrackingStatus> { ["ch1"] = TrackingStatus.Available }, run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Assert
        // ch2만 추적 제외여야 합니다.
        await Assert.That(changes.UntrackedCount).IsEqualTo(1);
        await using AppDbContext verifyContext = database.CreateContext();
        await Assert.That((await verifyContext.Channels.SingleAsync(c => c.ChannelId == "ch1")).Status)
            .IsEqualTo(TrackingStatus.Available);
        await Assert.That((await verifyContext.Channels.SingleAsync(c => c.ChannelId == "ch2")).Status)
            .IsEqualTo(TrackingStatus.Untracked);
    }

    /// <summary>
    /// 같은 날 다시 반영할 때 이번에 반환되지 않은 채널의 오늘자 통계만 지우는지 확인합니다.
    /// </summary>
    [Test]
    public async Task UpsertAsync_SameDayWithoutSomeChannels_RemovesOnlyTheirTodayStats()
    {
        // Arrange
        // 앞선 run이 채널 두 개의 오늘자 통계를 쓰고 끝난 상태를 만듭니다.
        await using AppDbContext dbContext = database.CreateContext();
        Run earlierRun = await SeedRunningRunAsync(dbContext);
        var writer = new ChannelWriter(dbContext, TimeProvider.System);
        await writer.UpsertAsync(
            [BaseChannelDto(), BaseChannelDto() with { ChannelId = "ch2" }], earlierRun, CancellationToken.None);
        earlierRun.Status = RunStatus.Succeeded;
        await dbContext.SaveChangesAsync();
        Run run = await SeedRunningRunAsync(dbContext);

        // Act
        // 이번 run은 ch1만 반영합니다.
        UpsertResult result = await writer.UpsertAsync([BaseChannelDto()], run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Assert
        // ch2의 통계만 지워지고, ch1의 통계는 이번 run의 것으로 남아야 합니다.
        await Assert.That(result.RemovedStatsCount).IsEqualTo(1);
        await using AppDbContext verifyContext = database.CreateContext();
        ChannelStatsDaily remaining = await verifyContext.ChannelStatsDailies.SingleAsync();
        await Assert.That(remaining.ChannelId).IsEqualTo("ch1");
        await Assert.That(remaining.RunId).IsEqualTo(run.Id);
    }

    /// <summary>
    /// 테스트 프레임워크가 테스트를 마친 뒤 호출하며, 여기서는 임시 데이터베이스를 지웁니다.
    /// </summary>
    public void Dispose()
    {
        database.Dispose();
    }
}
