using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Service.Workers;

namespace YoutubeStatKeeper.Tests.Workers;

public class CollectionHealthTests
{
    // 기본: RetryInterval 1h x 4 = 창 4h
    private static CollectionOptions Opts(string timeKst = "00:00") => new() { TimeKst = TimeOnly.Parse(timeKst) };

    private static DateTime Utc(int y, int m, int d, int h = 0, int mi = 0, int s = 0) =>
        new(y, m, d, h, mi, s, DateTimeKind.Utc);

    private static CollectionRun Run(int y, int m, int d) => new()
    {
        SnapshotDate = new DateOnly(y, m, d),
        Trigger = CollectionRunTrigger.Scheduled,
        Status = CollectionRunStatus.Succeeded,
        StartedAt = Utc(y, m, d),
    };

    [Test]
    public async Task NoRun_Unhealthy_WithExpectedDate()
    {
        // 2026-10-05 12:00 UTC = 10-05 21:00 KST, 예정 00:00 KST -> 기대 10-05
        var r = CollectionHealth.Evaluate(Utc(2026, 10, 5, 12), Opts(), null);
        await Assert.That(r.Healthy).IsFalse();
        await Assert.That(r.ExpectedSnapshotDate).IsEqualTo(new DateOnly(2026, 10, 5));
    }

    [Test]
    public async Task TodaysSnapshot_Healthy()
    {
        var r = CollectionHealth.Evaluate(Utc(2026, 10, 5, 12), Opts(), Run(2026, 10, 5));
        await Assert.That(r.Healthy).IsTrue();
        await Assert.That(r.Reason).IsEqualTo("최신 수집 완료");
    }

    [Test]
    public async Task FutureSnapshot_Healthy()
    {
        var r = CollectionHealth.Evaluate(Utc(2026, 10, 5, 12), Opts(), Run(2026, 10, 6));
        await Assert.That(r.Healthy).IsTrue();
    }

    [Test]
    public async Task BeforeTodaysSchedule_YesterdaySuccess_Healthy()
    {
        // 10-05 09:00 UTC = 18:00 KST, 예정 09:30 KST -> 아직 전 (10-05 00:30 UTC). 09:00 UTC > 00:30 UTC 이므로 다른 시각 사용
        // 10-05 00:00 UTC = 09:00 KST < 09:30 KST -> 기대 10-04
        var r = CollectionHealth.Evaluate(Utc(2026, 10, 5, 0), Opts("09:30"), Run(2026, 10, 4));
        await Assert.That(r.Healthy).IsTrue();
        await Assert.That(r.ExpectedSnapshotDate).IsEqualTo(new DateOnly(2026, 10, 4));
    }

    [Test]
    public async Task BeforeTodaysSchedule_TwoDayOldSuccess_Unhealthy()
    {
        var r = CollectionHealth.Evaluate(Utc(2026, 10, 5, 0), Opts("09:30"), Run(2026, 10, 3));
        await Assert.That(r.Healthy).IsFalse();
        await Assert.That(r.ExpectedSnapshotDate).IsEqualTo(new DateOnly(2026, 10, 4));
    }

    [Test]
    public async Task ExactlyAtDueTime_ExpectsToday_AndYesterdayIsInProgress()
    {
        // 09:30 KST = 00:30 UTC
        var r = CollectionHealth.Evaluate(Utc(2026, 10, 5, 0, 30), Opts("09:30"), Run(2026, 10, 4));
        await Assert.That(r.ExpectedSnapshotDate).IsEqualTo(new DateOnly(2026, 10, 5));
        await Assert.That(r.Healthy).IsTrue();
        await Assert.That(r.Reason).IsEqualTo("오늘 수집 진행 중");
    }

    [Test]
    public async Task OneSecondBeforeDueTime_ExpectsYesterday()
    {
        var r = CollectionHealth.Evaluate(Utc(2026, 10, 5, 0, 29, 59), Opts("09:30"), Run(2026, 10, 4));
        await Assert.That(r.ExpectedSnapshotDate).IsEqualTo(new DateOnly(2026, 10, 4));
        await Assert.That(r.Reason).IsEqualTo("최신 수집 완료");
    }

    [Test]
    public async Task Midnight_DueIsPreviousUtcDay()
    {
        // 00:00 KST = 15:00 UTC (전날). now = 10-04 15:00 UTC -> KST 10-05 00:00 정각
        var r = CollectionHealth.Evaluate(Utc(2026, 10, 4, 15), Opts(), Run(2026, 10, 4));
        await Assert.That(r.ExpectedSnapshotDate).IsEqualTo(new DateOnly(2026, 10, 5));
        await Assert.That(r.Healthy).IsTrue();

        var before = CollectionHealth.Evaluate(Utc(2026, 10, 4, 14, 59, 59), Opts(), Run(2026, 10, 4));
        await Assert.That(before.ExpectedSnapshotDate).IsEqualTo(new DateOnly(2026, 10, 4));
    }

    [Test]
    public async Task WindowBoundary_OneSecondInside_Healthy_AtWindowEnd_Unhealthy()
    {
        var due = Utc(2026, 10, 4, 15); // 00:00 KST 10-05
        var window = TimeSpan.FromHours(4);
        var yesterday = Run(2026, 10, 4);

        var inside = CollectionHealth.Evaluate(due + window - TimeSpan.FromSeconds(1), Opts(), yesterday);
        await Assert.That(inside.Healthy).IsTrue();

        var atEnd = CollectionHealth.Evaluate(due + window, Opts(), yesterday);
        await Assert.That(atEnd.Healthy).IsFalse();
        await Assert.That(atEnd.Reason).Contains("2026-10-05");
    }

    [Test]
    public async Task WindowFollowsOptions()
    {
        var options = Opts();
        options.RetryInterval = TimeSpan.FromMinutes(30);
        options.MaxRunsPerDay = 2;
        var due = Utc(2026, 10, 4, 15);

        await Assert.That(CollectionHealth.Evaluate(due.AddMinutes(59), options, Run(2026, 10, 4)).Healthy).IsTrue();
        await Assert.That(CollectionHealth.Evaluate(due.AddMinutes(60), options, Run(2026, 10, 4)).Healthy).IsFalse();
    }

    [Test]
    public async Task TwoDayOldSuccess_DuringWindow_Unhealthy()
    {
        var due = Utc(2026, 10, 4, 15);
        var r = CollectionHealth.Evaluate(due.AddMinutes(10), Opts(), Run(2026, 10, 3));
        await Assert.That(r.Healthy).IsFalse();
    }
}
