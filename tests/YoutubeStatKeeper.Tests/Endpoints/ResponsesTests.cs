using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Service.Endpoints;

namespace YoutubeStatKeeper.Tests.Endpoints;

/// <summary>
/// 엔티티를 API 응답으로 바꾸는 변환을 검증하는 테스트입니다.
/// </summary>
public class ResponsesTests
{
    /// <summary>
    /// 영상 응답이 콤마로 이은 태그와 국가 코드를 목록으로 나누는지 확인합니다.
    /// </summary>
    [Test]
    public async Task VideoResponseFrom_JoinedTagsAndRegions_SplitsIntoLists()
    {
        // Arrange
        // 태그와 국가 코드가 있는 영상을 준비합니다.
        var video = new Video
        {
            VideoId = "v1",
            Metadata = new VideoMetadata("T", "c1", "Ch", null, 123, Tags: "a,b", RegionAllowed: "JP,KR", RegionBlocked: "US"),
            Status = CollectionStatus.Unavailable,
        };

        // Act
        // 응답으로 바꿉니다.
        VideoResponse response = VideoResponse.From(video);

        // Assert
        // 목록이 나뉘고 나머지 값이 그대로여야 합니다.
        await Assert.That(response.Tags).IsEquivalentTo(new[] { "a", "b" });
        await Assert.That(response.RegionAllowed!).IsEquivalentTo(new[] { "JP", "KR" });
        await Assert.That(response.RegionBlocked!).IsEquivalentTo(new[] { "US" });
        await Assert.That(response.DurationSeconds).IsEqualTo(123);
        await Assert.That(response.Status).IsEqualTo(CollectionStatus.Unavailable);
    }

    /// <summary>
    /// 태그가 없으면 빈 목록이 되고, 국가 코드가 없으면 null로 남는지 확인합니다.
    /// </summary>
    [Test]
    public async Task VideoResponseFrom_NullTagsAndRegions_EmptyTagsAndNullRegions()
    {
        // Arrange
        // 태그와 국가 코드가 없는 영상을 준비합니다.
        var video = new Video { VideoId = "v1", Metadata = new VideoMetadata("T", "c1", "Ch", null, 0) };

        // Act
        // 응답으로 바꿉니다.
        VideoResponse response = VideoResponse.From(video);

        // Assert
        // 태그는 빈 목록, 국가 코드는 null이어야 합니다.
        await Assert.That(response.Tags).IsEmpty();
        await Assert.That(response.RegionAllowed).IsNull();
        await Assert.That(response.RegionBlocked).IsNull();
    }

    /// <summary>
    /// 빈 문자열은 빈 목록이 되고, null은 null로 남는지 확인합니다.
    /// </summary>
    [Test]
    public async Task SplitList_EmptyOrNull_EmptyListOrNull()
    {
        // Act & Assert
        // 빈 문자열은 빈 목록, null은 null이어야 합니다.
        await Assert.That(VideoResponse.SplitList("")!).IsEmpty();
        await Assert.That(VideoResponse.SplitList(null)).IsNull();
    }

    /// <summary>
    /// 채널 응답이 엔티티의 모든 필드를 옮기는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ChannelResponseFrom_Channel_MapsAllFields()
    {
        // Arrange
        // 모든 필드를 채운 채널을 준비합니다.
        var published = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var channel = new Channel
        {
            ChannelId = "c1",
            Metadata = new ChannelMetadata("T", "D", "@t", published),
            SubscriberCount = 10,
            HiddenSubscriberCount = false,
            ViewCount = 20,
            VideoCount = 3,
            Status = CollectionStatus.Untracked,
        };

        // Act
        // 응답으로 바꿉니다.
        ChannelResponse response = ChannelResponse.From(channel);

        // Assert
        // 모든 필드가 그대로 옮겨져야 합니다.
        await Assert.That(response.ChannelId).IsEqualTo("c1");
        await Assert.That(response.Title).IsEqualTo("T");
        await Assert.That(response.Description).IsEqualTo("D");
        await Assert.That(response.CustomUrl).IsEqualTo("@t");
        await Assert.That(response.PublishedAt).IsEqualTo(published);
        await Assert.That(response.SubscriberCount).IsEqualTo(10L);
        await Assert.That(response.HiddenSubscriberCount).IsFalse();
        await Assert.That(response.ViewCount).IsEqualTo(20L);
        await Assert.That(response.VideoCount).IsEqualTo(3L);
        await Assert.That(response.Status).IsEqualTo(CollectionStatus.Untracked);
    }

    /// <summary>
    /// 수집 run 응답이 엔티티의 모든 필드를 옮기는지 확인합니다.
    /// </summary>
    [Test]
    public async Task CollectionRunResponseFrom_Run_MapsAllFields()
    {
        // Arrange
        // 필드마다 다른 값을 넣은 run을 준비합니다.
        var started = new DateTime(2026, 10, 5, 1, 0, 0, DateTimeKind.Utc);
        var run = new CollectionRun
        {
            Id = 7,
            SnapshotDate = new DateOnly(2026, 10, 5),
            Trigger = CollectionRunTrigger.Manual,
            Status = CollectionRunStatus.Aborted,
            StartedAt = started,
            FinishedAt = started.AddMinutes(1),
            Error = "x",
            SourceCount = 100,
            VideoCount = 1,
            NewVideoCount = 2,
            VideoMetadataChangeCount = 3,
            ChannelCount = 4,
            NewChannelCount = 5,
            ChannelMetadataChangeCount = 6,
            UnavailableTransitionCount = 7,
            UntrackedTransitionCount = 8,
            QuotaUnits = 9,
        };

        // Act
        // 응답으로 바꿉니다.
        CollectionRunResponse response = CollectionRunResponse.From(run);

        // Assert
        // 모든 필드가 그대로 옮겨져야 합니다.
        await Assert.That(response.Id).IsEqualTo(7);
        await Assert.That(response.SnapshotDate).IsEqualTo(new DateOnly(2026, 10, 5));
        await Assert.That(response.Trigger).IsEqualTo(CollectionRunTrigger.Manual);
        await Assert.That(response.Status).IsEqualTo(CollectionRunStatus.Aborted);
        await Assert.That(response.StartedAt).IsEqualTo(started);
        await Assert.That(response.FinishedAt).IsEqualTo(started.AddMinutes(1));
        await Assert.That(response.Error).IsEqualTo("x");
        await Assert.That(response.SourceCount).IsEqualTo(100);
        await Assert.That(response.VideoCount).IsEqualTo(1);
        await Assert.That(response.NewVideoCount).IsEqualTo(2);
        await Assert.That(response.VideoMetadataChangeCount).IsEqualTo(3);
        await Assert.That(response.ChannelCount).IsEqualTo(4);
        await Assert.That(response.NewChannelCount).IsEqualTo(5);
        await Assert.That(response.ChannelMetadataChangeCount).IsEqualTo(6);
        await Assert.That(response.UnavailableTransitionCount).IsEqualTo(7);
        await Assert.That(response.UntrackedTransitionCount).IsEqualTo(8);
        await Assert.That(response.QuotaUnits).IsEqualTo(9);
    }
}
