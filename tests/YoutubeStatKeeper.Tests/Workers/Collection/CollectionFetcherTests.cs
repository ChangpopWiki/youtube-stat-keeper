using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using YoutubeStatKeeper.Core.VideoSource;
using YoutubeStatKeeper.Core.YouTube;
using YoutubeStatKeeper.Service.Workers.Collection;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

public class CollectionFetcherTests
{
    private static CollectionFetcher CreateFetcher(IVideoIdSource source, IYouTubeClient youTube) => new(
        source,
        youTube,
        new RetryPolicy(NullLogger<RetryPolicy>.Instance),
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
        Title: $"Title {id}",
        ChannelId: channelId,
        ChannelTitle: "Chan",
        PublishedAt: new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        DurationSeconds: 100,
        Tags: null,
        Description: null,
        CategoryId: null,
        ViewCount: 1,
        LikeCount: 2,
        CommentCount: 3);

    private static ChannelDto Channel(string id) => new(
        ChannelId: id,
        Title: $"Title {id}",
        Description: null,
        CustomUrl: null,
        PublishedAt: new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        SubscriberCount: 10,
        ViewCount: 20,
        VideoCount: 1);

    [Test]
    public async Task FetchAsync_120SourceIds_CallsVideosInBatchesOf50()
    {
        var ids = Enumerable.Range(0, 120).Select(i => $"v{i}").ToList();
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
            "v1" or "v2" => "chA",
            "v3" => "chB",
            _ => "",
        });

        var snapshot = await CreateFetcher(SourceOf(["v1", "v2", "v3", "v4"]), youTube).FetchAsync(CancellationToken.None);

        await youTube.Received(1).GetChannelsAsync(
            Arg.Is<IReadOnlyList<string>>(l => l.OrderBy(x => x).SequenceEqual(new[] { "chA", "chB" })),
            Arg.Any<CancellationToken>());
        await Assert.That(snapshot.Channels.Select(c => c.ChannelId).Order()).IsEquivalentTo(["chA", "chB"]);
    }

    [Test]
    public async Task FetchAsync_QuotaUnits_IsVideoCallsPlusChannelCalls()
    {
        // 영상 120개 = 3회, 채널 60개 = 2회
        var ids = Enumerable.Range(0, 120).Select(i => $"v{i}").ToList();
        var youTube = CreateYouTube(id => $"ch{int.Parse(id[1..]) % 60}");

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

        await Assert.That(async () => await CreateFetcher(SourceOf(["v1"]), youTube).FetchAsync(CancellationToken.None))
            .Throws<InvalidOperationException>();
    }
}
