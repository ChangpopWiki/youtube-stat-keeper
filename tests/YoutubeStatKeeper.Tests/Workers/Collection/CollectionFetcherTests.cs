using TUnit.Assertions.Enums;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using YoutubeStatKeeper.Core.VideoSource;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.YouTube;
using YoutubeStatKeeper.Service.Workers.Collection;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

public class CollectionFetcherTests
{
    private static CollectionFetcher CreateFetcher(IVideoIdSource source, IYouTubeClient youTube) => new(
        source,
        youTube,
        new RetryPolicy(TimeProvider.System, NullLogger<RetryPolicy>.Instance),
        NullLogger<CollectionFetcher>.Instance);

    private static IVideoIdSource SourceOf(IEnumerable<string> ids)
    {
        var source = Substitute.For<IVideoIdSource>();
        source.GetTrackedVideoIdsAsync(Arg.Any<CancellationToken>()).Returns(ids.ToList());
        return source;
    }

    private static IYouTubeClient CreateYouTube(Func<string, string> channelOf)
    {
        var youTube = Substitute.For<IYouTubeClient>();
        youTube.GetVideosAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(ci => ci.Arg<IReadOnlyList<string>>().Select(id => Video(id, channelOf(id))).ToList());
        youTube.GetChannelsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(ci => ci.Arg<IReadOnlyList<string>>().Select(Channel).ToList());
        return youTube;
    }

    private static VideoDto Video(string id, string channelId) => new(
        VideoId: id,
        Metadata: new VideoMetadata(
            Title: $"Title {id}",
            ChannelId: channelId,
            ChannelTitle: "Chan",
            PublishedAt: new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            DurationSeconds: 100,
            Tags: null,
            Description: null,
            CategoryId: null),
        ViewCount: 1,
        LikeCount: 2,
        CommentCount: 3);

    private static ChannelDto Channel(string id) => new(
        ChannelId: id,
        Metadata: new ChannelMetadata(
            Title: $"Title {id}",
            Description: null,
            CustomUrl: null,
            PublishedAt: new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
        SubscriberCount: 10,
        ViewCount: 20,
        VideoCount: 1);

    [Test]
    public async Task FetchAsync_120SourceIds_CallsVideosInBatchesOf50()
    {
        var ids = Enumerable.Range(0, 120).Select(i => $"vid{i:D8}").ToList();
        var youTube = CreateYouTube(_ => "ch1");

        var snapshot = await CreateFetcher(SourceOf(ids), youTube).FetchAsync(CancellationToken.None);

        var videoCalls = youTube.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(IYouTubeClient.GetVideosAsync))
            .Select(c => ((IReadOnlyList<string>)c.GetArguments()[0]!).Count)
            .ToList();
        await Assert.That(videoCalls).IsEquivalentTo([50, 50, 20]);
        await Assert.That(snapshot.SourceIds.Count).IsEqualTo(120);
        await Assert.That(snapshot.Videos.Count).IsEqualTo(120);
    }

    [Test]
    public async Task FetchAsync_ChannelIds_AreDistinctAndNonEmpty()
    {
        var youTube = CreateYouTube(id => id switch
        {
            "vid00000001" or "vid00000002" => "chA",
            "vid00000003" => "chB",
            _ => "",
        });

        var snapshot = await CreateFetcher(SourceOf(["vid00000001", "vid00000002", "vid00000003", "vid00000004"]), youTube).FetchAsync(CancellationToken.None);

        await youTube.Received(1).GetChannelsAsync(
            Arg.Is<IReadOnlyList<string>>(l => l.OrderBy(x => x).SequenceEqual(new[] { "chA", "chB" })),
            Arg.Any<CancellationToken>());
        await Assert.That(snapshot.Channels.Select(c => c.ChannelId).Order()).IsEquivalentTo(["chA", "chB"]);
    }

    [Test]
    public async Task FetchAsync_QuotaUnits_IsVideoCallsPlusChannelCalls()
    {
        // 영상 120개 = 3회, 채널 60개 = 2회
        var ids = Enumerable.Range(0, 120).Select(i => $"vid{i:D8}").ToList();
        var youTube = CreateYouTube(id => $"ch{int.Parse(id[3..]) % 60}");

        var snapshot = await CreateFetcher(SourceOf(ids), youTube).FetchAsync(CancellationToken.None);

        await Assert.That(snapshot.QuotaUnits).IsEqualTo(5);
        await Assert.That(snapshot.Channels.Count).IsEqualTo(60);
    }

    [Test]
    public async Task FetchAsync_NoSourceIds_MakesNoApiCalls()
    {
        var youTube = CreateYouTube(_ => "ch1");

        var snapshot = await CreateFetcher(SourceOf([]), youTube).FetchAsync(CancellationToken.None);

        await Assert.That(snapshot.QuotaUnits).IsEqualTo(0);
        await Assert.That(snapshot.Videos).IsEmpty();
        await Assert.That(snapshot.Channels).IsEmpty();
        await Assert.That(youTube.ReceivedCalls()).IsEmpty();
    }

    [Test]
    public async Task FetchAsync_ChannelFetchFails_ExceptionPropagates()
    {
        var youTube = CreateYouTube(_ => "ch1");
        youTube.GetChannelsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns<IReadOnlyList<ChannelDto>>(_ => throw new InvalidOperationException("boom"));

        await Assert.That(async () => await CreateFetcher(SourceOf(["vid00000001"]), youTube).FetchAsync(CancellationToken.None))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task FetchAsync_InvalidAndDuplicateSourceIds_AreDroppedBeforeCallingYouTube()
    {
        var youTube = CreateYouTube(_ => "ch1");
        var source = SourceOf(["vid00000001", "bad", " vid00000002 ", "vid00000001", "toolongvideoid1", "vid00000003"]);

        var snapshot = await CreateFetcher(source, youTube).FetchAsync(CancellationToken.None);

        await youTube.Received(1).GetVideosAsync(
            Arg.Is<IReadOnlyList<string>>(l => l.SequenceEqual(new[] { "vid00000001", "vid00000002", "vid00000003" })),
            Arg.Any<CancellationToken>());
        await Assert.That(snapshot.SourceIds).IsEquivalentTo(new[] { "vid00000001", "vid00000002", "vid00000003" }, CollectionOrdering.Matching);
        await Assert.That(snapshot.Videos.Count).IsEqualTo(3);
    }

    [Test]
    public async Task FetchAsync_AllSourceIdsInvalid_MakesNoApiCalls()
    {
        var youTube = CreateYouTube(_ => "ch1");

        var snapshot = await CreateFetcher(SourceOf(["v1", "v2"]), youTube).FetchAsync(CancellationToken.None);

        await Assert.That(snapshot.SourceIds).IsEmpty();
        await Assert.That(youTube.ReceivedCalls()).IsEmpty();
    }
}
