using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.YouTube;
using YoutubeStatKeeper.Service.Workers.Collection;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

public class CollectionSnapshotTests
{
    private static VideoDto Video(string id, string channelId) =>
        new(id, new VideoMetadata($"Title {id}", channelId, "Chan", null, 0), 1, 2, 3);

    private static ChannelDto Channel(string id) =>
        new(id, new ChannelMetadata($"Title {id}", null, null, null), 10, 20, 1);

    [Test]
    public async Task MissingVideoIds_SourceIdsNotReturnedByApi()
    {
        var snapshot = new CollectionSnapshot(["v1", "v2", "v3"], [Video("v1", "ch1"), Video("v3", "ch1")], [], 1);

        await Assert.That(snapshot.MissingVideoIds).IsEquivalentTo(new[] { "v2" });
    }

    [Test]
    public async Task ReferencedChannelIds_DistinctAndSkipsEmpty()
    {
        var snapshot = new CollectionSnapshot(
            ["v1", "v2", "v3"], [Video("v1", "ch1"), Video("v2", "ch1"), Video("v3", "")], [], 1);

        await Assert.That(snapshot.ReferencedChannelIds).IsEquivalentTo(new[] { "ch1" });
    }

    [Test]
    public async Task MissingChannelIds_ReferencedButNotReturned()
    {
        var snapshot = new CollectionSnapshot(
            ["v1", "v2"], [Video("v1", "ch1"), Video("v2", "ch2")], [Channel("ch1")], 2);

        await Assert.That(snapshot.MissingChannelIds).IsEquivalentTo(new[] { "ch2" });
    }
}
