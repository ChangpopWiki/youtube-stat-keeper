using YoutubeStatKeeper.Service.Models;
using YoutubeStatKeeper.Service.Pipeline;
using static YoutubeStatKeeper.Tests.Pipeline.PipelineFixtures;

namespace YoutubeStatKeeper.Tests.Pipeline;

/// <summary>
/// <see cref="FetchResult"/>의 참조 채널과 추적 상태 결정을 검증하는 테스트입니다.
/// </summary>
public class FetchResultTests
{
    /// <summary>
    /// 소스 영상 중 반환된 것은 Available, 반환되지 않은 것은 Unavailable로 정하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task VideoStatuses_SomeSourceIdsNotReturned_MarksThemUnavailable()
    {
        // Arrange
        // v2를 반환하지 않은 수집 결과를 준비합니다.
        var fetchResult = new FetchResult(["v1", "v2", "v3"], [Video("v1", "ch1"), Video("v3", "ch1")], [], 1);

        // Act & Assert
        // 소스 영상 셋만 담기고, v2만 Unavailable이어야 합니다.
        IReadOnlyDictionary<string, TrackingStatus> statuses = fetchResult.VideoStatuses;
        await Assert.That(statuses.Count).IsEqualTo(3);
        await Assert.That(statuses["v1"]).IsEqualTo(TrackingStatus.Available);
        await Assert.That(statuses["v2"]).IsEqualTo(TrackingStatus.Unavailable);
        await Assert.That(statuses["v3"]).IsEqualTo(TrackingStatus.Available);
    }

    /// <summary>
    /// 참조 채널 ID에서 중복과 빈 값을 빼는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ReferencedChannelIds_DuplicateAndEmpty_DistinctAndSkipsEmpty()
    {
        // Arrange
        // 같은 채널을 두 번, 빈 채널을 한 번 참조하는 수집 결과를 준비합니다.
        var fetchResult = new FetchResult(
            ["v1", "v2", "v3"], [Video("v1", "ch1"), Video("v2", "ch1"), Video("v3", "")], [], 1);

        // Act & Assert
        // ch1 하나만 남아야 합니다.
        await Assert.That(fetchResult.ReferencedChannelIds).IsEquivalentTo(new[] { "ch1" });
    }

    /// <summary>
    /// 참조 채널 중 반환된 것은 Available, 반환되지 않은 것은 Unavailable로 정하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ChannelStatuses_ReferencedButNotReturned_MarksThemUnavailable()
    {
        // Arrange
        // ch2를 반환하지 않은 수집 결과를 준비합니다.
        var fetchResult = new FetchResult(
            ["v1", "v2"], [Video("v1", "ch1"), Video("v2", "ch2")], [Channel("ch1")], 2);

        // Act & Assert
        // 참조 채널 둘만 담기고, ch2만 Unavailable이어야 합니다.
        IReadOnlyDictionary<string, TrackingStatus> statuses = fetchResult.ChannelStatuses;
        await Assert.That(statuses.Count).IsEqualTo(2);
        await Assert.That(statuses["ch1"]).IsEqualTo(TrackingStatus.Available);
        await Assert.That(statuses["ch2"]).IsEqualTo(TrackingStatus.Unavailable);
    }
}
