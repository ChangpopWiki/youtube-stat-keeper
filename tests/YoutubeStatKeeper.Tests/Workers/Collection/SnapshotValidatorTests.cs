using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Service.Workers.Collection;
using static YoutubeStatKeeper.Tests.Workers.Collection.CollectionFixtures;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

/// <summary>
/// <see cref="SnapshotValidator"/>의 소스 이상 가드를 검증하는 테스트입니다.
/// </summary>
public class SnapshotValidatorTests
{
    // 직전 대비 허용하는 하한 비율
    private const double Threshold = 0.5;

    /// <summary>
    /// 소스 ID와 반환 영상 수만 정한 스냅숏을 만듭니다.
    /// </summary>
    /// <param name="sourceCount">소스 ID 수.</param>
    /// <param name="videoCount">API가 반환한 영상 수.</param>
    /// <returns>스냅숏.</returns>
    private static CollectionSnapshot Snapshot(int sourceCount, int videoCount) => new(
        Enumerable.Range(0, sourceCount).Select(i => $"vid{i:D8}").ToList(),
        Enumerable.Range(0, videoCount).Select(i => Video($"vid{i:D8}")).ToList(),
        [],
        0);

    /// <summary>
    /// 비교 기준이 될 직전 성공 run을 만듭니다.
    /// </summary>
    /// <param name="sourceCount">직전 소스 ID 수. 모르면 null.</param>
    /// <param name="videoCount">직전 반환 영상 수.</param>
    /// <returns>직전 성공 run.</returns>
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

    /// <summary>
    /// 소스 ID가 0개면 직전 run이 없어도 중단하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Validate_ZeroSourceIds_ReturnsReason()
    {
        // Act & Assert
        // 중단 사유가 있어야 합니다.
        await Assert.That(SnapshotValidator.Validate(Snapshot(0, 0), null, Threshold, allowShrink: false)).IsNotNull();
    }

    /// <summary>
    /// 비교할 직전 run이 없으면 통과하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Validate_NoPreviousRun_ReturnsNull()
    {
        // Act & Assert
        // 중단 사유가 없어야 합니다.
        await Assert.That(SnapshotValidator.Validate(Snapshot(3, 3), null, Threshold, allowShrink: false)).IsNull();
    }

    /// <summary>
    /// 소스 ID가 하한 아래로 줄면 중단하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Validate_SourceBelowThreshold_ReturnsReason()
    {
        // Act
        // 100개에서 49개로 줄어든 스냅숏을 검증합니다.
        string? reason = SnapshotValidator.Validate(Snapshot(49, 49), Previous(100, 100), Threshold, allowShrink: false);

        // Assert
        // 중단 사유가 있어야 합니다.
        await Assert.That(reason).IsNotNull();
    }

    /// <summary>
    /// 소스 ID가 정확히 하한이면 통과하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Validate_SourceExactlyAtThreshold_ReturnsNull()
    {
        // Act & Assert
        // 100개에서 50개면 통과해야 합니다.
        await Assert.That(SnapshotValidator.Validate(Snapshot(50, 50), Previous(100, 100), Threshold, allowShrink: false))
            .IsNull();
    }

    /// <summary>
    /// 소스는 정상인데 반환 영상이 하한 아래로 줄면 중단하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Validate_VideosBelowThresholdWithHealthySource_ReturnsReason()
    {
        // Act
        // 소스는 그대로이고 반환 영상만 49개인 스냅숏을 검증합니다.
        string? reason = SnapshotValidator.Validate(Snapshot(100, 49), Previous(100, 100), Threshold, allowShrink: false);

        // Assert
        // 중단 사유가 있어야 합니다.
        await Assert.That(reason).IsNotNull();
    }

    /// <summary>
    /// 반환 영상이 정확히 하한이면 통과하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Validate_VideosExactlyAtThreshold_ReturnsNull()
    {
        // Act & Assert
        // 반환 영상이 50개면 통과해야 합니다.
        await Assert.That(SnapshotValidator.Validate(Snapshot(100, 50), Previous(100, 100), Threshold, allowShrink: false))
            .IsNull();
    }

    /// <summary>
    /// 직전 소스 수를 모르면 소스 규칙은 건너뛰고 영상 수 규칙만 적용하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Validate_PreviousSourceCountNull_SkipsSourceRule()
    {
        // Act & Assert
        // 소스가 크게 줄어도 통과하고, 반환 영상이 줄면 중단해야 합니다.
        await Assert.That(SnapshotValidator.Validate(Snapshot(1, 100), Previous(null, 100), Threshold, allowShrink: false))
            .IsNull();
        await Assert.That(SnapshotValidator.Validate(Snapshot(100, 49), Previous(null, 100), Threshold, allowShrink: false))
            .IsNotNull();
    }

    /// <summary>
    /// 직전 반환 영상이 0개면 영상 수 규칙을 건너뛰는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Validate_PreviousVideoCountZero_SkipsVideoRule()
    {
        // Act & Assert
        // 통과해야 합니다.
        await Assert.That(SnapshotValidator.Validate(Snapshot(10, 0), Previous(10, 0), Threshold, allowShrink: false)).IsNull();
    }

    /// <summary>
    /// 우회를 요청하면 소스 0개를 포함한 모든 규칙을 건너뛰는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Validate_AllowShrink_BypassesAllRulesIncludingZeroSource()
    {
        // Act & Assert
        // 어떤 스냅숏이든 통과해야 합니다.
        await Assert.That(SnapshotValidator.Validate(Snapshot(0, 0), Previous(100, 100), Threshold, allowShrink: true)).IsNull();
        await Assert.That(SnapshotValidator.Validate(Snapshot(1, 1), Previous(100, 100), Threshold, allowShrink: true)).IsNull();
    }
}
