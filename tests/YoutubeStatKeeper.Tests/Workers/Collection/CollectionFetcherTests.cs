using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TUnit.Assertions.Enums;
using YoutubeStatKeeper.Core.VideoSource;
using YoutubeStatKeeper.Core.YouTube;
using YoutubeStatKeeper.Service.Workers.Collection;
using static YoutubeStatKeeper.Tests.Workers.Collection.CollectionFixtures;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

/// <summary>
/// <see cref="CollectionFetcher"/>의 소스 정규화, API 청크 호출, 쿼터 집계를 검증하는 테스트입니다.
/// </summary>
public class CollectionFetcherTests
{
    /// <summary>
    /// 시스템 시계를 쓰는 수집기를 만듭니다.
    /// </summary>
    /// <param name="source">영상 ID 소스.</param>
    /// <param name="youTube">YouTube 클라이언트.</param>
    /// <returns>수집기.</returns>
    private static CollectionFetcher CreateFetcher(IVideoIdSource source, IYouTubeClient youTube) => new(
        source,
        youTube,
        new RetryPolicy(TimeProvider.System, NullLogger<RetryPolicy>.Instance),
        NullLogger<CollectionFetcher>.Instance);

    /// <summary>
    /// 소스 ID 120개를 50개 단위로 나눠 조회하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task FetchAsync_120SourceIds_CallsVideosInBatchesOf50()
    {
        // Arrange
        // 영상 ID 120개를 준비합니다.
        List<string> ids = Enumerable.Range(0, 120).Select(i => $"vid{i:D8}").ToList();
        IYouTubeClient youTube = YouTubeReturningAll();

        // Act
        // 수집합니다.
        CollectionSnapshot snapshot = await CreateFetcher(SourceOf(ids), youTube).FetchAsync(CancellationToken.None);

        // Assert
        // 영상 조회가 50, 50, 20개로 나뉘고 모두 받아야 합니다.
        List<int> videoCallSizes = youTube.ReceivedCalls()
            .Where(call => call.GetMethodInfo().Name == nameof(IYouTubeClient.GetVideosAsync))
            .Select(call => call.GetArguments()[0] is IReadOnlyList<string> chunk ? chunk.Count : 0)
            .ToList();
        await Assert.That(videoCallSizes).IsEquivalentTo([50, 50, 20]);
        await Assert.That(snapshot.SourceIds.Count).IsEqualTo(120);
        await Assert.That(snapshot.Videos.Count).IsEqualTo(120);
    }

    /// <summary>
    /// 채널은 중복과 빈 ID를 빼고 조회하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task FetchAsync_DuplicateAndEmptyChannelIds_AreDistinctAndNonEmpty()
    {
        // Arrange
        // 두 영상이 chA, 한 영상이 chB, 한 영상은 채널 없음인 응답을 준비합니다.
        IYouTubeClient youTube = YouTubeReturningAll(id => id switch
        {
            "vid00000001" or "vid00000002" => "chA",
            "vid00000003" => "chB",
            _ => "",
        });
        IVideoIdSource source = SourceOf("vid00000001", "vid00000002", "vid00000003", "vid00000004");

        // Act
        // 수집합니다.
        CollectionSnapshot snapshot = await CreateFetcher(source, youTube).FetchAsync(CancellationToken.None);

        // Assert
        // 채널 조회는 chA, chB로 한 번이어야 합니다.
        await youTube.Received(1).GetChannelsAsync(
            Arg.Is<IReadOnlyList<string>>(channelIds => channelIds.Order().SequenceEqual(new[] { "chA", "chB" })),
            Arg.Any<CancellationToken>());
        await Assert.That(snapshot.Channels.Select(c => c.ChannelId).Order()).IsEquivalentTo(["chA", "chB"]);
    }

    /// <summary>
    /// 쿼터가 영상 호출 수와 채널 호출 수의 합인지 확인합니다.
    /// </summary>
    [Test]
    public async Task FetchAsync_QuotaUnits_IsVideoCallsPlusChannelCalls()
    {
        // Arrange
        // 영상 120개(3회)가 채널 60개(2회)를 참조하게 합니다.
        List<string> ids = Enumerable.Range(0, 120).Select(i => $"vid{i:D8}").ToList();
        IYouTubeClient youTube = YouTubeReturningAll(id => $"ch{int.Parse(id[3..]) % 60}");

        // Act
        // 수집합니다.
        CollectionSnapshot snapshot = await CreateFetcher(SourceOf(ids), youTube).FetchAsync(CancellationToken.None);

        // Assert
        // 쿼터는 5, 채널은 60개여야 합니다.
        await Assert.That(snapshot.QuotaUnits).IsEqualTo(5);
        await Assert.That(snapshot.Channels.Count).IsEqualTo(60);
    }

    /// <summary>
    /// 소스 ID가 없으면 API를 부르지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task FetchAsync_NoSourceIds_MakesNoApiCalls()
    {
        // Arrange
        // API 대역을 준비합니다.
        IYouTubeClient youTube = YouTubeReturningAll();

        // Act
        // 빈 소스로 수집합니다.
        CollectionSnapshot snapshot = await CreateFetcher(SourceOf(), youTube).FetchAsync(CancellationToken.None);

        // Assert
        // 빈 스냅숏이고 호출이 없어야 합니다.
        await Assert.That(snapshot.QuotaUnits).IsEqualTo(0);
        await Assert.That(snapshot.Videos).IsEmpty();
        await Assert.That(snapshot.Channels).IsEmpty();
        await Assert.That(youTube.ReceivedCalls()).IsEmpty();
    }

    /// <summary>
    /// 채널 조회가 계속 실패하면 예외가 그대로 나가는지 확인합니다.
    /// </summary>
    [Test]
    public async Task FetchAsync_ChannelFetchFails_ExceptionPropagates()
    {
        // Arrange
        // 채널 조회가 항상 실패하게 합니다.
        IYouTubeClient youTube = YouTubeReturningAll();
        youTube.GetChannelsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns<IReadOnlyList<ChannelDto>>(_ => throw new InvalidOperationException("boom"));

        // Act & Assert
        // 예외가 나야 합니다.
        await Assert.That(async () => await CreateFetcher(SourceOf("vid00000001"), youTube).FetchAsync(CancellationToken.None))
            .Throws<InvalidOperationException>();
    }

    /// <summary>
    /// 잘못된 ID와 중복 ID를 API 호출 전에 빼는지 확인합니다.
    /// </summary>
    [Test]
    public async Task FetchAsync_InvalidAndDuplicateSourceIds_AreDroppedBeforeCallingYouTube()
    {
        // Arrange
        // 잘못된 ID, 공백, 중복이 섞인 소스를 준비합니다.
        IYouTubeClient youTube = YouTubeReturningAll();
        IVideoIdSource source = SourceOf("vid00000001", "bad", " vid00000002 ", "vid00000001", "toolongvideoid1", "vid00000003");

        // Act
        // 수집합니다.
        CollectionSnapshot snapshot = await CreateFetcher(source, youTube).FetchAsync(CancellationToken.None);

        // Assert
        // 정규화된 세 ID로만 조회해야 합니다.
        await youTube.Received(1).GetVideosAsync(
            Arg.Is<IReadOnlyList<string>>(videoIds => videoIds.SequenceEqual(new[] { "vid00000001", "vid00000002", "vid00000003" })),
            Arg.Any<CancellationToken>());
        await Assert.That(snapshot.SourceIds)
            .IsEquivalentTo(new[] { "vid00000001", "vid00000002", "vid00000003" }, CollectionOrdering.Matching);
        await Assert.That(snapshot.Videos.Count).IsEqualTo(3);
    }

    /// <summary>
    /// 소스 ID가 모두 잘못됐으면 API를 부르지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task FetchAsync_AllSourceIdsInvalid_MakesNoApiCalls()
    {
        // Arrange
        // API 대역을 준비합니다.
        IYouTubeClient youTube = YouTubeReturningAll();

        // Act
        // 잘못된 ID만 있는 소스로 수집합니다.
        CollectionSnapshot snapshot = await CreateFetcher(SourceOf("v1", "v2"), youTube).FetchAsync(CancellationToken.None);

        // Assert
        // 소스 ID가 비고 호출이 없어야 합니다.
        await Assert.That(snapshot.SourceIds).IsEmpty();
        await Assert.That(youTube.ReceivedCalls()).IsEmpty();
    }
}
