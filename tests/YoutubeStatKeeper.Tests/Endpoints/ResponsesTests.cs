using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Service.Endpoints;

namespace YoutubeStatKeeper.Tests.Endpoints;

public class ResponsesTests
{
    [Test]
    public async Task VideoResponse_SplitsTagsAndRegions()
    {
        var r = VideoResponse.From(new Video
        {
            VideoId = "v1",
            Metadata = new VideoMetadata("T", "c1", "Ch", null, 123, Tags: "a,b", RegionAllowed: "JP,KR", RegionBlocked: "US"),
            Status = CollectionStatus.Unavailable,
        });

        await Assert.That(r.Tags).IsEquivalentTo(new[] { "a", "b" });
        await Assert.That(r.RegionAllowed!).IsEquivalentTo(new[] { "JP", "KR" });
        await Assert.That(r.RegionBlocked!).IsEquivalentTo(new[] { "US" });
        await Assert.That(r.DurationSeconds).IsEqualTo(123);
        await Assert.That(r.Status).IsEqualTo(CollectionStatus.Unavailable);
    }

    [Test]
    public async Task VideoResponse_NullTags_EmptyArray_NullRegionsStayNull()
    {
        var r = VideoResponse.From(new Video { VideoId = "v1", Metadata = new VideoMetadata("T", "c1", "Ch", null, 0) });

        await Assert.That(r.Tags).IsEmpty();
        await Assert.That(r.RegionAllowed).IsNull();
        await Assert.That(r.RegionBlocked).IsNull();
    }

    [Test]
    public async Task SplitList_EmptyString_EmptyList()
    {
        await Assert.That(VideoResponse.SplitList("")!).IsEmpty();
        await Assert.That(VideoResponse.SplitList(null)).IsNull();
    }

    [Test]
    public async Task ChannelResponse_MapsFields()
    {
        var published = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var r = ChannelResponse.From(new Channel
        {
            ChannelId = "c1", Metadata = new ChannelMetadata("T", "D", "@t", published),
            SubscriberCount = 10, HiddenSubscriberCount = false, ViewCount = 20, VideoCount = 3,
            Status = CollectionStatus.Untracked,
        });

        await Assert.That(r.ChannelId).IsEqualTo("c1");
        await Assert.That(r.Title).IsEqualTo("T");
        await Assert.That(r.Description).IsEqualTo("D");
        await Assert.That(r.CustomUrl).IsEqualTo("@t");
        await Assert.That(r.PublishedAt).IsEqualTo(published);
        await Assert.That(r.SubscriberCount).IsEqualTo(10L);
        await Assert.That(r.HiddenSubscriberCount).IsFalse();
        await Assert.That(r.ViewCount).IsEqualTo(20L);
        await Assert.That(r.VideoCount).IsEqualTo(3L);
        await Assert.That(r.Status).IsEqualTo(CollectionStatus.Untracked);
    }

    [Test]
    public async Task CollectionRunResponse_MapsFields()
    {
        var started = new DateTime(2026, 10, 5, 1, 0, 0, DateTimeKind.Utc);
        var r = CollectionRunResponse.From(new CollectionRun
        {
            Id = 7, SnapshotDate = new DateOnly(2026, 10, 5), Trigger = CollectionRunTrigger.Manual,
            Status = CollectionRunStatus.Aborted, StartedAt = started, FinishedAt = started.AddMinutes(1),
            Error = "x", SourceCount = 100, VideoCount = 1, NewVideoCount = 2, VideoMetadataChangeCount = 3,
            ChannelCount = 4, NewChannelCount = 5, ChannelMetadataChangeCount = 6,
            UnavailableTransitionCount = 7, UntrackedTransitionCount = 8, QuotaUnits = 9,
        });

        await Assert.That(r.Id).IsEqualTo(7);
        await Assert.That(r.SnapshotDate).IsEqualTo(new DateOnly(2026, 10, 5));
        await Assert.That(r.Trigger).IsEqualTo(CollectionRunTrigger.Manual);
        await Assert.That(r.Status).IsEqualTo(CollectionRunStatus.Aborted);
        await Assert.That(r.StartedAt).IsEqualTo(started);
        await Assert.That(r.FinishedAt).IsEqualTo(started.AddMinutes(1));
        await Assert.That(r.Error).IsEqualTo("x");
        await Assert.That(r.SourceCount).IsEqualTo(100);
        await Assert.That(r.VideoCount).IsEqualTo(1);
        await Assert.That(r.NewVideoCount).IsEqualTo(2);
        await Assert.That(r.VideoMetadataChangeCount).IsEqualTo(3);
        await Assert.That(r.ChannelCount).IsEqualTo(4);
        await Assert.That(r.NewChannelCount).IsEqualTo(5);
        await Assert.That(r.ChannelMetadataChangeCount).IsEqualTo(6);
        await Assert.That(r.UnavailableTransitionCount).IsEqualTo(7);
        await Assert.That(r.UntrackedTransitionCount).IsEqualTo(8);
        await Assert.That(r.QuotaUnits).IsEqualTo(9);
    }
}
