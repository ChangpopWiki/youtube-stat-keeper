using Microsoft.EntityFrameworkCore;
using NSubstitute;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.VideoSource;
using YoutubeStatKeeper.Core.YouTube;
using YoutubeStatKeeper.Service.Workers.Collection;
using static YoutubeStatKeeper.Tests.Workers.Collection.CollectionFixtures;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

/// <summary>
/// 수집이 영상·채널의 이용 가능, 이용 불가, 추적 제외 상태와 그 이력을 바르게 남기는지 검증하는 테스트입니다.
/// </summary>
public class CollectionServiceAvailabilityTests : IDisposable
{
    // 테스트마다 새로 만드는 임시 데이터베이스
    private readonly TestDatabase database = new();

    /// <summary>
    /// 새 DB 컨텍스트를 쓰는 수집 서비스를 만듭니다.
    /// </summary>
    /// <param name="source">영상 ID 소스.</param>
    /// <param name="youTube">YouTube 클라이언트.</param>
    /// <returns>수집 서비스.</returns>
    private CollectionService CreateService(IVideoIdSource source, IYouTubeClient youTube) =>
        CollectionFixtures.CreateService(database.CreateContext(), source, youTube);

    /// <summary>
    /// 요청과 관계없이 정해진 영상과 채널을 돌려주는 YouTube 클라이언트 대역을 만듭니다.
    /// </summary>
    /// <param name="videos">돌려줄 영상.</param>
    /// <param name="channels">돌려줄 채널.</param>
    /// <returns>YouTube 클라이언트 대역.</returns>
    private static IYouTubeClient YouTubeReturning(List<VideoDto> videos, List<ChannelDto> channels)
    {
        var youTube = Substitute.For<IYouTubeClient>();
        youTube.GetVideosAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(videos);
        youTube.GetChannelsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(channels);
        return youTube;
    }

    /// <summary>
    /// 영상 대역이 돌려줄 영상 목록을 바꿉니다.
    /// </summary>
    /// <param name="youTube">YouTube 클라이언트 대역.</param>
    /// <param name="videos">새로 돌려줄 영상.</param>
    private static void ReturnVideos(IYouTubeClient youTube, List<VideoDto> videos) =>
        youTube.GetVideosAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(videos);

    /// <summary>
    /// 소스 대역이 돌려줄 ID 목록을 바꿉니다.
    /// </summary>
    /// <param name="source">영상 ID 소스 대역.</param>
    /// <param name="ids">새로 돌려줄 ID.</param>
    private static void ReturnIds(IVideoIdSource source, params List<string> ids) =>
        source.GetTrackedVideoIdsAsync(Arg.Any<CancellationToken>()).Returns(ids);

    /// <summary>
    /// 스키마를 만들고 이용 가능한 채널 ch1을 넣습니다.
    /// </summary>
    /// <returns>저장을 마치면 완료되는 작업.</returns>
    private async Task SeedAvailableChannelAsync()
    {
        await using AppDbContext dbContext = database.CreateContext();
        await dbContext.Database.MigrateAsync();
        dbContext.Channels.Add(new Channel
        {
            ChannelId = "ch1",
            Metadata = new ChannelMetadata("Chan", null, null, null),
            Status = CollectionStatus.Available,
            UpdatedAt = DateTime.UtcNow,
        });
        await dbContext.SaveChangesAsync();
    }

    /// <summary>
    /// 영상의 상태 이력을 기록 순서대로 읽습니다.
    /// </summary>
    /// <param name="videoId">영상 ID.</param>
    /// <returns>상태 이력.</returns>
    private async Task<List<VideoStatusHistory>> VideoHistoryAsync(string videoId)
    {
        await using AppDbContext dbContext = database.CreateContext();
        return await dbContext.VideoStatusHistories.Where(h => h.VideoId == videoId).OrderBy(h => h.Id).ToListAsync();
    }

    /// <summary>
    /// 영상의 현재 수집 상태를 새 컨텍스트로 읽습니다.
    /// </summary>
    /// <param name="videoId">영상 ID.</param>
    /// <returns>수집 상태. 영상이 없으면 null.</returns>
    private async Task<CollectionStatus?> VideoStatusAsync(string videoId)
    {
        await using AppDbContext dbContext = database.CreateContext();
        return (await dbContext.Videos.FindAsync([videoId]))?.Status;
    }

    /// <summary>
    /// 참조됐지만 반환되지 않은 채널을 이용 불가로 바꾸는지 확인합니다.
    /// </summary>
    [Test]
    public async Task RunAsync_ChannelReferencedButNotReturned_MarksChannelUnavailable()
    {
        // Arrange
        // 기존 채널 ch1과, ch1을 참조하지만 채널은 돌려주지 않는 API를 준비합니다.
        await SeedAvailableChannelAsync();
        IYouTubeClient youTube = YouTubeReturning([Video("vid00000001", "ch1")], []);

        // Act
        // 수집합니다.
        await CreateService(SourceOf("vid00000001"), youTube).RunAsync(CollectionRunTrigger.Manual);

        // Assert
        // ch1이 이용 불가여야 합니다.
        await using AppDbContext dbContext = database.CreateContext();
        Channel? channel = await dbContext.Channels.FindAsync(["ch1"]);
        await Assert.That(channel?.Status).IsEqualTo(CollectionStatus.Unavailable);
    }

    /// <summary>
    /// 이용 불가였던 채널이 다시 반환되면 이용 가능으로 돌아오는지 확인합니다.
    /// </summary>
    [Test]
    public async Task RunAsync_ChannelReturnedAgain_RestoresAvailability()
    {
        // Arrange
        // ch1을 돌려주지 않는 API로 한 번 수집해 이용 불가로 만듭니다.
        await SeedAvailableChannelAsync();
        IVideoIdSource source = SourceOf("vid00000001");
        IYouTubeClient youTube = YouTubeReturning([Video("vid00000001", "ch1")], []);
        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);
        Channel? afterMissing;
        await using (AppDbContext dbContext = database.CreateContext())
            afterMissing = await dbContext.Channels.FindAsync(["ch1"]);

        // Act
        // ch1을 다시 돌려주게 하고 수집합니다.
        youTube.GetChannelsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns([Channel("ch1")]);
        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);

        // Assert
        // 이용 불가였다가 이용 가능으로 돌아와야 합니다.
        await Assert.That(afterMissing?.Status).IsEqualTo(CollectionStatus.Unavailable);
        await using AppDbContext verifyContext = database.CreateContext();
        await Assert.That((await verifyContext.Channels.FindAsync(["ch1"]))?.Status).IsEqualTo(CollectionStatus.Available);
    }

    /// <summary>
    /// 처음 수집할 때 Available 상태 이력을 한 번만 남기는지 확인합니다.
    /// </summary>
    [Test]
    public async Task RunAsync_FirstCollection_CreatesAvailableStatusHistoryOnce()
    {
        // Arrange
        // 빈 스키마와 영상 하나, 채널 하나를 돌려주는 API를 준비합니다.
        await database.MigrateAsync();
        IVideoIdSource source = SourceOf("vid00000001");
        IYouTubeClient youTube = YouTubeReturning([Video("vid00000001", "ch1")], [Channel("ch1")]);

        // Act
        // 같은 날 두 번 수집합니다.
        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);
        List<VideoStatusHistory> videoHistory = await VideoHistoryAsync("vid00000001");
        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);

        // Assert
        // 영상·채널 모두 Available 이력 하나여야 하고, 다시 수집해도 늘지 않아야 합니다.
        await using AppDbContext dbContext = database.CreateContext();
        await Assert.That(await VideoStatusAsync("vid00000001")).IsEqualTo(CollectionStatus.Available);
        await Assert.That(videoHistory.Count).IsEqualTo(1);
        await Assert.That(videoHistory[0].Status).IsEqualTo(CollectionStatus.Available);
        List<ChannelStatusHistory> channelHistory = await dbContext.ChannelStatusHistories
            .Where(h => h.ChannelId == "ch1")
            .ToListAsync();
        await Assert.That(channelHistory.Count).IsEqualTo(1);
        await Assert.That(channelHistory[0].Status).IsEqualTo(CollectionStatus.Available);
        await Assert.That(await dbContext.VideoStatusHistories.CountAsync(h => h.VideoId == "vid00000001")).IsEqualTo(1);
    }

    /// <summary>
    /// 반환되지 않게 된 영상을 이용 불가로 바꾸고, 다시 수집해도 이력을 겹쳐 남기지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task RunAsync_VideoNoLongerReturned_MarksUnavailableWithHistoryAndNoDuplicateOnRerun()
    {
        // Arrange
        // 영상을 한 번 수집해 둡니다.
        await database.MigrateAsync();
        IVideoIdSource source = SourceOf("vid00000001");
        IYouTubeClient youTube = YouTubeReturning([Video("vid00000001", "ch1")], [Channel("ch1")]);
        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);

        // Act
        // 영상이 비공개·삭제된 것처럼 반환하지 않게 하고 수집합니다.
        // 반환 영상이 전부 사라지는 변화는 소스 이상 가드 대상이므로, 상태 전이 검증을 위해 우회합니다.
        ReturnVideos(youTube, []);
        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual, allowShrink: true);
        List<VideoStatusHistory> history = await VideoHistoryAsync("vid00000001");

        // 이용 불가인 채로 다시 수집합니다.
        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);

        // Assert
        // 이용 불가이고 이력은 Available → Unavailable 두 개뿐이어야 합니다.
        await using AppDbContext dbContext = database.CreateContext();
        await Assert.That(await VideoStatusAsync("vid00000001")).IsEqualTo(CollectionStatus.Unavailable);
        await Assert.That(history.Count).IsEqualTo(2);
        await Assert.That(history[0].Status).IsEqualTo(CollectionStatus.Available);
        await Assert.That(history[1].Status).IsEqualTo(CollectionStatus.Unavailable);
        await Assert.That(await dbContext.VideoStatusHistories.CountAsync(h => h.VideoId == "vid00000001")).IsEqualTo(2);
    }

    /// <summary>
    /// 이용 불가였던 영상이 다시 반환되면 이용 가능으로 돌아오는지 확인합니다.
    /// </summary>
    [Test]
    public async Task RunAsync_VideoReturnedAgain_RestoresAvailability()
    {
        // Arrange
        // 영상을 수집한 뒤, 반환하지 않게 해서 이용 불가로 만듭니다.
        // 반환 영상이 전부 사라지는 변화는 소스 이상 가드 대상이므로, 상태 전이 검증을 위해 우회합니다.
        await database.MigrateAsync();
        IVideoIdSource source = SourceOf("vid00000001");
        IYouTubeClient youTube = YouTubeReturning([Video("vid00000001", "ch1")], [Channel("ch1")]);
        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);
        ReturnVideos(youTube, []);
        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual, allowShrink: true);

        // Act
        // 다시 반환하게 하고 수집합니다.
        ReturnVideos(youTube, [Video("vid00000001", "ch1")]);
        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);

        // Assert
        // 이용 가능으로 돌아오고, 마지막 이력이 Available이어야 합니다.
        await Assert.That(await VideoStatusAsync("vid00000001")).IsEqualTo(CollectionStatus.Available);
        List<VideoStatusHistory> history = await VideoHistoryAsync("vid00000001");
        await Assert.That(history.Count).IsEqualTo(3);
        await Assert.That(history[2].Status).IsEqualTo(CollectionStatus.Available);
    }

    /// <summary>
    /// 소스에서 빠진 영상을 추적 제외로 바꾸고, 다시 들어오면 이용 가능으로 돌리는지 확인합니다.
    /// </summary>
    [Test]
    public async Task RunAsync_VideoDroppedFromSource_MarksUntrackedAndRestoresWhenReadded()
    {
        // Arrange
        // 영상 두 개를 수집해 둡니다.
        await database.MigrateAsync();
        IVideoIdSource source = SourceOf("vid00000001", "vid00000002");
        IYouTubeClient youTube = YouTubeReturningAll();
        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);

        // Act
        // v2를 소스에서 빼고 두 번 수집한 뒤, 다시 넣고 수집합니다.
        ReturnIds(source, "vid00000001");
        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);
        CollectionStatus? video1AfterDrop = await VideoStatusAsync("vid00000001");
        CollectionStatus? video2AfterDrop = await VideoStatusAsync("vid00000002");
        List<VideoStatusHistory> afterDrop = await VideoHistoryAsync("vid00000002");
        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);
        List<VideoStatusHistory> afterRerun = await VideoHistoryAsync("vid00000002");
        ReturnIds(source, "vid00000001", "vid00000002");
        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);
        List<VideoStatusHistory> afterReadd = await VideoHistoryAsync("vid00000002");

        // Assert
        // 빠진 v2만 추적 제외가 되고, 다시 수집해도 이력이 늘지 않으며, 다시 들어오면 이용 가능이어야 합니다.
        await Assert.That(video1AfterDrop).IsEqualTo(CollectionStatus.Available);
        await Assert.That(video2AfterDrop).IsEqualTo(CollectionStatus.Untracked);
        await Assert.That(afterDrop[^1].Status).IsEqualTo(CollectionStatus.Untracked);
        await Assert.That(afterRerun.Count).IsEqualTo(afterDrop.Count);
        await Assert.That(await VideoStatusAsync("vid00000002")).IsEqualTo(CollectionStatus.Available);
        await Assert.That(afterReadd[^1].Status).IsEqualTo(CollectionStatus.Available);
    }

    /// <summary>
    /// 더 이상 어떤 영상도 참조하지 않는 채널을 추적 제외로 바꾸는지 확인합니다.
    /// </summary>
    [Test]
    public async Task RunAsync_ChannelNoLongerReferenced_MarksChannelUntracked()
    {
        // Arrange
        // v1은 ch1, v2는 ch2를 참조하게 해서 수집해 둡니다.
        await database.MigrateAsync();
        IVideoIdSource source = SourceOf("vid00000001", "vid00000002");
        IYouTubeClient youTube = YouTubeReturningAll(id => id == "vid00000001" ? "ch1" : "ch2");
        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);

        // Act
        // ch2를 참조하는 유일한 영상 v2를 소스에서 빼고 수집합니다.
        ReturnIds(source, "vid00000001");
        await CreateService(source, youTube).RunAsync(CollectionRunTrigger.Manual);

        // Assert
        // ch2는 추적 제외이고 이력도 남아야 하며, ch1은 그대로여야 합니다.
        await using AppDbContext dbContext = database.CreateContext();
        await Assert.That((await dbContext.Channels.FindAsync(["ch2"]))?.Status).IsEqualTo(CollectionStatus.Untracked);
        List<ChannelStatusHistory> history = await dbContext.ChannelStatusHistories
            .Where(h => h.ChannelId == "ch2")
            .OrderBy(h => h.Id).ToListAsync();
        await Assert.That(history[^1].Status).IsEqualTo(CollectionStatus.Untracked);
        await Assert.That((await dbContext.Channels.FindAsync(["ch1"]))?.Status).IsEqualTo(CollectionStatus.Available);
    }

    /// <summary>
    /// 상태를 DB에 문자열로 저장하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task RunAsync_StatusColumns_StoredAsString()
    {
        // Arrange
        // 영상 하나, 채널 하나를 돌려주는 API를 준비합니다.
        await database.MigrateAsync();
        IYouTubeClient youTube = YouTubeReturning([Video("vid00000001", "ch1")], [Channel("ch1")]);

        // Act
        // 수집합니다.
        await CreateService(SourceOf("vid00000001"), youTube).RunAsync(CollectionRunTrigger.Manual);

        // Assert
        // 상태 이력 테이블에 "Available" 문자열이 있어야 합니다.
        await using AppDbContext dbContext = database.CreateContext();
        List<string> videoStatuses = await dbContext.Database
            .SqlQueryRaw<string>("""SELECT DISTINCT status AS "Value" FROM video_status_history""")
            .ToListAsync();
        await Assert.That(videoStatuses).Contains("Available");
        List<string> channelStatuses = await dbContext.Database
            .SqlQueryRaw<string>("""SELECT DISTINCT status AS "Value" FROM channel_status_history""")
            .ToListAsync();
        await Assert.That(channelStatuses).Contains("Available");
    }

    /// <summary>
    /// 테스트 프레임워크가 테스트를 마친 뒤 호출하며, 여기서는 임시 데이터베이스를 지웁니다.
    /// </summary>
    public void Dispose()
    {
        database.Dispose();
    }
}
