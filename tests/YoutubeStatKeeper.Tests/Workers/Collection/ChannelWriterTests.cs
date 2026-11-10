using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.YouTube;
using YoutubeStatKeeper.Service.Workers.Collection;
using static YoutubeStatKeeper.Tests.Workers.Collection.CollectionFixtures;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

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
        CollectionRun run = await SeedRunningRunAsync(dbContext);
        ChannelDto dto = BaseChannelDto();

        // Act
        // 채널을 반영합니다.
        var writer = new ChannelWriter(dbContext, TimeProvider.System);
        UpsertResult result = await writer.UpsertAsync([dto], run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Assert
        // 추가로 세고, 채널 행·통계 행·이력 행에 채널의 값이 들어가야 합니다.
        await Assert.That(result).IsEqualTo(new UpsertResult(NewCount: 1, MetadataChangeCount: 0));
        await using AppDbContext verifyContext = database.CreateContext();
        Channel channel = await verifyContext.Channels.SingleAsync();
        await Assert.That(channel.ChannelId).IsEqualTo("ch1");
        await Assert.That(channel.Metadata).IsEqualTo(dto.Metadata);
        await Assert.That(channel.SubscriberCount).IsEqualTo(10);
        await Assert.That(channel.HiddenSubscriberCount).IsTrue();
        await Assert.That(channel.ViewCount).IsEqualTo(20);
        await Assert.That(channel.VideoCount).IsEqualTo(30);
        await Assert.That(channel.Status).IsEqualTo(CollectionStatus.Available);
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
        await Assert.That(statusHistory.Status).IsEqualTo(CollectionStatus.Available);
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
        CollectionRun run = await SeedRunningRunAsync(dbContext);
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
        await Assert.That(statsOnly).IsEqualTo(new UpsertResult(NewCount: 0, MetadataChangeCount: 0));
        await Assert.That(renamed).IsEqualTo(new UpsertResult(NewCount: 0, MetadataChangeCount: 1));
        await using AppDbContext verifyContext = database.CreateContext();
        List<ChannelMetadataHistory> history = await verifyContext.ChannelMetadataHistories.OrderBy(h => h.Id).ToListAsync();
        await Assert.That(history.Count).IsEqualTo(2);
        await Assert.That(history[1].Metadata.Title).IsEqualTo("Renamed");
        await Assert.That((await verifyContext.Channels.SingleAsync()).Metadata.Title).IsEqualTo("Renamed");
        await Assert.That((await verifyContext.ChannelStatsDailies.SingleAsync()).SubscriberCount).IsEqualTo(999);
    }

    /// <summary>
    /// 상태 전이를 되풀이해도 바뀔 때마다 한 번씩만 이력을 남기는지 확인합니다.
    /// </summary>
    [Test]
    public async Task TransitionAsync_ThenUpsert_RecordsEachStatusChangeOnce()
    {
        // Arrange
        // 채널을 반영해 둡니다.
        await using AppDbContext dbContext = database.CreateContext();
        CollectionRun run = await SeedRunningRunAsync(dbContext);
        var writer = new ChannelWriter(dbContext, TimeProvider.System);
        await writer.UpsertAsync([BaseChannelDto()], run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Act
        // 이용 불가로 두 번 바꾼 뒤 다시 반영합니다.
        int first = await writer.TransitionAsync(["ch1"], CollectionStatus.Unavailable, run, CancellationToken.None);
        await dbContext.SaveChangesAsync();
        int repeated = await writer.TransitionAsync(["ch1"], CollectionStatus.Unavailable, run, CancellationToken.None);
        await dbContext.SaveChangesAsync();
        await writer.UpsertAsync([BaseChannelDto()], run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Assert
        // 두 번째 전이는 세지 않고, 이력은 Available → Unavailable → Available이어야 합니다.
        await Assert.That(first).IsEqualTo(1);
        await Assert.That(repeated).IsEqualTo(0);
        await using AppDbContext verifyContext = database.CreateContext();
        List<CollectionStatus> statuses = await verifyContext.ChannelStatusHistories
            .OrderBy(h => h.Id)
            .Select(h => h.Status)
            .ToListAsync();
        await Assert.That(statuses).IsEquivalentTo(
            new[] { CollectionStatus.Available, CollectionStatus.Unavailable, CollectionStatus.Available });
        await Assert.That((await verifyContext.Channels.SingleAsync()).Status).IsEqualTo(CollectionStatus.Available);
    }

    /// <summary>
    /// 추적 목록 밖의 채널만 추적 제외로 바꾸는지 확인합니다.
    /// </summary>
    [Test]
    public async Task UntrackAllExceptAsync_TrackedSet_MarksOnlyChannelsOutsideIt()
    {
        // Arrange
        // 채널 두 개를 반영해 둡니다.
        await using AppDbContext dbContext = database.CreateContext();
        CollectionRun run = await SeedRunningRunAsync(dbContext);
        var writer = new ChannelWriter(dbContext, TimeProvider.System);
        await writer.UpsertAsync(
            [BaseChannelDto(), BaseChannelDto() with { ChannelId = "ch2" }], run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Act
        // ch1만 추적합니다.
        int untracked = await writer.UntrackAllExceptAsync(new HashSet<string> { "ch1" }, run, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Assert
        // ch2만 추적 제외여야 합니다.
        await Assert.That(untracked).IsEqualTo(1);
        await using AppDbContext verifyContext = database.CreateContext();
        await Assert.That((await verifyContext.Channels.SingleAsync(c => c.ChannelId == "ch1")).Status)
            .IsEqualTo(CollectionStatus.Available);
        await Assert.That((await verifyContext.Channels.SingleAsync(c => c.ChannelId == "ch2")).Status)
            .IsEqualTo(CollectionStatus.Untracked);
    }

    /// <summary>
    /// 같은 날 다시 수집할 때 이번 run이 쓰지 않은 오늘자 채널 통계만 지우는지 확인합니다.
    /// </summary>
    [Test]
    public async Task RemoveStaleStatsAsync_RowsFromEarlierRun_RemovesOnlyThoseNotRewritten()
    {
        // Arrange
        // 앞선 run이 채널 두 개의 오늘자 통계를 쓰고 끝난 상태를 만듭니다.
        await using AppDbContext dbContext = database.CreateContext();
        CollectionRun earlierRun = await SeedRunningRunAsync(dbContext);
        var writer = new ChannelWriter(dbContext, TimeProvider.System);
        await writer.UpsertAsync(
            [BaseChannelDto(), BaseChannelDto() with { ChannelId = "ch2" }], earlierRun, CancellationToken.None);
        earlierRun.Status = CollectionRunStatus.Succeeded;
        await dbContext.SaveChangesAsync();
        CollectionRun run = await SeedRunningRunAsync(dbContext);

        // Act
        // 이번 run은 ch1만 다시 쓰고, 쓰지 않은 행을 지웁니다.
        await writer.UpsertAsync([BaseChannelDto()], run, CancellationToken.None);
        await dbContext.SaveChangesAsync();
        int removed = await writer.RemoveStaleStatsAsync(run, CancellationToken.None);

        // Assert
        // ch2의 통계만 지워지고, ch1의 통계는 이번 run의 것으로 남아야 합니다.
        await Assert.That(removed).IsEqualTo(1);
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
