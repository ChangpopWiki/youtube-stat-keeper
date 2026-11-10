using YoutubeStatKeeper.Service.Workers.Collection;
using static YoutubeStatKeeper.Tests.Workers.Collection.CollectionFixtures;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

/// <summary>
/// <see cref="CollectionSnapshot"/>의 파생 ID 목록을 검증하는 테스트입니다.
/// </summary>
public class CollectionSnapshotTests
{
    /// <summary>
    /// 소스에는 있지만 API가 반환하지 않은 영상을 빠진 영상으로 보는지 확인합니다.
    /// </summary>
    [Test]
    public async Task MissingVideoIds_SourceIdsNotReturnedByApi_ListsThem()
    {
        // Arrange
        // v2를 반환하지 않은 스냅숏을 준비합니다.
        var snapshot = new CollectionSnapshot(["v1", "v2", "v3"], [Video("v1", "ch1"), Video("v3", "ch1")], [], 1);

        // Act & Assert
        // v2만 빠진 영상이어야 합니다.
        await Assert.That(snapshot.MissingVideoIds).IsEquivalentTo(new[] { "v2" });
    }

    /// <summary>
    /// 참조 채널 ID에서 중복과 빈 값을 빼는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ReferencedChannelIds_DuplicateAndEmpty_DistinctAndSkipsEmpty()
    {
        // Arrange
        // 같은 채널을 두 번, 빈 채널을 한 번 참조하는 스냅숏을 준비합니다.
        var snapshot = new CollectionSnapshot(
            ["v1", "v2", "v3"], [Video("v1", "ch1"), Video("v2", "ch1"), Video("v3", "")], [], 1);

        // Act & Assert
        // ch1 하나만 남아야 합니다.
        await Assert.That(snapshot.ReferencedChannelIds).IsEquivalentTo(new[] { "ch1" });
    }

    /// <summary>
    /// 참조됐지만 API가 반환하지 않은 채널을 빠진 채널로 보는지 확인합니다.
    /// </summary>
    [Test]
    public async Task MissingChannelIds_ReferencedButNotReturned_ListsThem()
    {
        // Arrange
        // ch2를 반환하지 않은 스냅숏을 준비합니다.
        var snapshot = new CollectionSnapshot(
            ["v1", "v2"], [Video("v1", "ch1"), Video("v2", "ch2")], [Channel("ch1")], 2);

        // Act & Assert
        // ch2만 빠진 채널이어야 합니다.
        await Assert.That(snapshot.MissingChannelIds).IsEquivalentTo(new[] { "ch2" });
    }
}
