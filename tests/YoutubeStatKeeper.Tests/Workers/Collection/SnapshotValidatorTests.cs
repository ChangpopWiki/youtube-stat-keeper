using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.YouTube;
using YoutubeStatKeeper.Service.Workers.Collection;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

public class SnapshotValidatorTests
{
    private const double Threshold = 0.5;

    private static CollectionSnapshot Snapshot(int sourceCount, int videoCount) => new(
        Enumerable.Range(0, sourceCount).Select(i => $"vid{i:D8}").ToList(),
        Enumerable.Range(0, videoCount).Select(i => Video($"vid{i:D8}")).ToList(),
        [],
        0);

    private static VideoDto Video(string id) => new(
        VideoId: id,
        Metadata: new VideoMetadata(
            Title: $"Title {id}",
            ChannelId: "ch1",
            ChannelTitle: "Chan",
            PublishedAt: new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            DurationSeconds: 100,
            Tags: null,
            Description: null,
            CategoryId: null),
        ViewCount: 1,
        LikeCount: 2,
        CommentCount: 3);

    private static CollectionRun Previous(int? sourceCount, int videoCount) => new()
    {
        Id = 7,
        SnapshotDate = new DateOnly(2026, 10, 5),
        Trigger = CollectionRunTrigger.Scheduled,
        Status = CollectionRunStatus.Succeeded,
        StartedAt = new DateTime(2026, 10, 5, 0, 0, 0, DateTimeKind.Utc),
        SourceCount = sourceCount,
        VideoCount = videoCount,
    };

    [Test]
    public async Task Validate_ZeroSourceIds_ReturnsReason()
    {
        await Assert.That(SnapshotValidator.Validate(Snapshot(0, 0), null, Threshold, false)).IsNotNull();
    }

    [Test]
    public async Task Validate_NoPreviousRun_ReturnsNull()
    {
        await Assert.That(SnapshotValidator.Validate(Snapshot(3, 3), null, Threshold, false)).IsNull();
    }

    [Test]
    public async Task Validate_SourceBelowThreshold_ReturnsReason()
    {
        var reason = SnapshotValidator.Validate(Snapshot(49, 49), Previous(100, 100), Threshold, false);
        await Assert.That(reason).IsNotNull();
    }

    [Test]
    public async Task Validate_SourceExactlyAtThreshold_ReturnsNull()
    {
        await Assert.That(SnapshotValidator.Validate(Snapshot(50, 50), Previous(100, 100), Threshold, false)).IsNull();
    }

    [Test]
    public async Task Validate_VideosBelowThresholdWithHealthySource_ReturnsReason()
    {
        var reason = SnapshotValidator.Validate(Snapshot(100, 49), Previous(100, 100), Threshold, false);
        await Assert.That(reason).IsNotNull();
    }

    [Test]
    public async Task Validate_VideosExactlyAtThreshold_ReturnsNull()
    {
        await Assert.That(SnapshotValidator.Validate(Snapshot(100, 50), Previous(100, 100), Threshold, false)).IsNull();
    }

    [Test]
    public async Task Validate_PreviousSourceCountNull_SkipsSourceRule()
    {
        // 소스 규칙은 건너뛰고, 영상 수 규칙만 적용된다.
        await Assert.That(SnapshotValidator.Validate(Snapshot(1, 100), Previous(null, 100), Threshold, false)).IsNull();
        await Assert.That(SnapshotValidator.Validate(Snapshot(100, 49), Previous(null, 100), Threshold, false)).IsNotNull();
    }

    [Test]
    public async Task Validate_PreviousVideoCountZero_SkipsVideoRule()
    {
        await Assert.That(SnapshotValidator.Validate(Snapshot(10, 0), Previous(10, 0), Threshold, false)).IsNull();
    }

    [Test]
    public async Task Validate_AllowShrink_BypassesAllRulesIncludingZeroSource()
    {
        await Assert.That(SnapshotValidator.Validate(Snapshot(0, 0), Previous(100, 100), Threshold, true)).IsNull();
        await Assert.That(SnapshotValidator.Validate(Snapshot(1, 1), Previous(100, 100), Threshold, true)).IsNull();
    }
}
