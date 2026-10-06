using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Service.Workers;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

public class CollectionScheduleTests
{
    // 기본 예정 시각(00:00 KST)에서 2026-01-10 KST의 예정 시각은 2026-01-09 15:00 UTC
    private static readonly DateTime Scheduled = new(2026, 1, 9, 15, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime NextScheduled = Scheduled.AddDays(1);

    private static readonly CollectionOptions Defaults = new();

    private static DateTime Utc(int day, int hour, int minute = 0, int second = 0) =>
        new(2026, 1, day, hour, minute, second, DateTimeKind.Utc);

    private static CollectionRun Run(
        CollectionRunStatus status,
        CollectionRunTrigger trigger = CollectionRunTrigger.Scheduled,
        DateTime? finishedAt = null) => new()
    {
        SnapshotDate = KstDate.DateOf(Scheduled),
        Status = status,
        Trigger = trigger,
        StartedAt = Scheduled,
        FinishedAt = finishedAt,
    };

    [Test]
    public async Task Decide_BeforeScheduledTime_WaitsUntilScheduledTime()
    {
        // 06:00 KST = 21:00 UTC (전날). 자정 설정에서는 "예정 시각 전"이 존재하지 않는다.
        var options = new CollectionOptions { TimeKst = new TimeOnly(6, 0) };

        var decision = CollectionSchedule.Decide(Utc(9, 20, 59, 59), options, []);

        await Assert.That(decision.RunNow).IsFalse();
        await Assert.That(decision.WaitUntilUtc).IsEqualTo(Utc(9, 21));
    }

    [Test]
    public async Task Decide_ExactlyAtScheduledTime_RunsNow()
    {
        var decision = CollectionSchedule.Decide(Scheduled, Defaults, []);

        await Assert.That(decision.RunNow).IsTrue();
        await Assert.That(decision.WaitUntilUtc).IsNull();
    }

    [Test]
    public async Task Decide_BeforeScheduledTime_TakesPrecedenceOverRuns()
    {
        var options = new CollectionOptions { TimeKst = new TimeOnly(6, 0) };
        var runs = new[] { Run(CollectionRunStatus.Succeeded, finishedAt: Utc(9, 20)) };

        var decision = CollectionSchedule.Decide(Utc(9, 20, 59), options, runs);

        await Assert.That(decision.WaitUntilUtc).IsEqualTo(Utc(9, 21));
    }

    [Test]
    public async Task Decide_NonMidnightTime_WaitsUntilScheduledBoundary()
    {
        // 09:30 KST = 00:30 UTC
        var options = new CollectionOptions { TimeKst = new TimeOnly(9, 30) };

        var before = CollectionSchedule.Decide(Utc(10, 0, 29, 59), options, []);
        await Assert.That(before.WaitUntilUtc).IsEqualTo(Utc(10, 0, 30));

        var at = CollectionSchedule.Decide(Utc(10, 0, 30), options, []);
        await Assert.That(at.RunNow).IsTrue();
    }

    [Test]
    public async Task Decide_NonMidnightTimeAfterSuccess_WaitsUntilTomorrowsScheduledTime()
    {
        var options = new CollectionOptions { TimeKst = new TimeOnly(9, 30) };
        var runs = new[] { Run(CollectionRunStatus.Succeeded, finishedAt: Utc(10, 1)) };

        var decision = CollectionSchedule.Decide(Utc(10, 2), options, runs);

        await Assert.That(decision.WaitUntilUtc).IsEqualTo(Utc(11, 0, 30));
    }

    [Test]
    public async Task Decide_SucceededToday_WaitsUntilTomorrowsScheduledTime()
    {
        var runs = new[] { Run(CollectionRunStatus.Succeeded, finishedAt: Utc(9, 16)) };

        var decision = CollectionSchedule.Decide(Utc(9, 20), Defaults, runs);

        await Assert.That(decision.WaitUntilUtc).IsEqualTo(NextScheduled);
    }

    [Test]
    public async Task Decide_SucceededAndRunning_SucceededWins()
    {
        var runs = new[]
        {
            Run(CollectionRunStatus.Running),
            Run(CollectionRunStatus.Succeeded, finishedAt: Utc(9, 16)),
        };

        var decision = CollectionSchedule.Decide(Utc(9, 20), Defaults, runs);

        await Assert.That(decision.WaitUntilUtc).IsEqualTo(NextScheduled);
    }

    [Test]
    public async Task Decide_RunningToday_RechecksAfterRunningRecheckDelay()
    {
        var now = Utc(9, 20);
        var runs = new[] { Run(CollectionRunStatus.Running) };

        var decision = CollectionSchedule.Decide(now, Defaults, runs);

        await Assert.That(decision.WaitUntilUtc).IsEqualTo(now + CollectionSchedule.RunningRecheckDelay);
    }

    [Test]
    public async Task Decide_RunningToday_TakesPrecedenceOverMaxRunsAndRetryInterval()
    {
        var now = Utc(9, 20);
        var runs = Enumerable.Range(0, 4)
            .Select(_ => Run(CollectionRunStatus.Failed, finishedAt: now))
            .Append(Run(CollectionRunStatus.Running))
            .ToList();

        var decision = CollectionSchedule.Decide(now, Defaults, runs);

        await Assert.That(decision.WaitUntilUtc).IsEqualTo(now + CollectionSchedule.RunningRecheckDelay);
    }

    [Test]
    public async Task Decide_MaxScheduledRunsReached_WaitsUntilTomorrow()
    {
        var options = new CollectionOptions { MaxRunsPerDay = 2, RetryInterval = TimeSpan.FromMinutes(1) };
        var runs = new[]
        {
            Run(CollectionRunStatus.Failed, finishedAt: Utc(9, 16)),
            Run(CollectionRunStatus.Failed, finishedAt: Utc(9, 17)),
        };

        var decision = CollectionSchedule.Decide(Utc(9, 23), options, runs);

        await Assert.That(decision.WaitUntilUtc).IsEqualTo(NextScheduled);
    }

    [Test]
    public async Task Decide_ManualFailuresDoNotConsumeMaxRuns()
    {
        var options = new CollectionOptions { MaxRunsPerDay = 2, RetryInterval = TimeSpan.FromMinutes(1) };
        var runs = new[]
        {
            Run(CollectionRunStatus.Failed, CollectionRunTrigger.Manual, Utc(9, 16)),
            Run(CollectionRunStatus.Failed, CollectionRunTrigger.Manual, Utc(9, 17)),
            Run(CollectionRunStatus.Failed, CollectionRunTrigger.Manual, Utc(9, 18)),
            Run(CollectionRunStatus.Failed, CollectionRunTrigger.Scheduled, Utc(9, 19)),
        };

        var decision = CollectionSchedule.Decide(Utc(9, 23), options, runs);

        await Assert.That(decision.RunNow).IsTrue();
    }

    [Test]
    public async Task Decide_WithinRetryInterval_WaitsUntilRetryTime()
    {
        var finished = Utc(9, 16);
        var runs = new[] { Run(CollectionRunStatus.Failed, finishedAt: finished) };

        var decision = CollectionSchedule.Decide(Utc(9, 16, 30), Defaults, runs);

        await Assert.That(decision.WaitUntilUtc).IsEqualTo(finished + Defaults.RetryInterval);
    }

    [Test]
    public async Task Decide_ExactlyAtRetryTime_RunsNow()
    {
        var finished = Utc(9, 16);
        var runs = new[] { Run(CollectionRunStatus.Failed, finishedAt: finished) };

        var decision = CollectionSchedule.Decide(finished + Defaults.RetryInterval, Defaults, runs);

        await Assert.That(decision.RunNow).IsTrue();
    }

    [Test]
    public async Task Decide_ManualFailedRunFinishedAt_DelaysRetry()
    {
        var finished = Utc(9, 16);
        var runs = new[] { Run(CollectionRunStatus.Failed, CollectionRunTrigger.Manual, finished) };

        var decision = CollectionSchedule.Decide(Utc(9, 16, 10), Defaults, runs);

        await Assert.That(decision.WaitUntilUtc).IsEqualTo(finished + Defaults.RetryInterval);
    }

    [Test]
    public async Task Decide_UsesLatestFinishedAtAmongRuns()
    {
        var runs = new[]
        {
            Run(CollectionRunStatus.Failed, finishedAt: Utc(9, 16)),
            Run(CollectionRunStatus.Failed, finishedAt: Utc(9, 18)),
        };

        var decision = CollectionSchedule.Decide(Utc(9, 18, 10), Defaults, runs);

        await Assert.That(decision.WaitUntilUtc).IsEqualTo(Utc(9, 19));
    }

    [Test]
    public async Task Decide_RetryTimePastTomorrowsScheduledTime_IsCappedAtTomorrow()
    {
        // 14:30 UTC에 끝났으면 재시도 시각 15:30이 내일 예정 시각(15:00)을 넘는다.
        var runs = new[] { Run(CollectionRunStatus.Failed, finishedAt: Utc(10, 14, 30)) };

        var decision = CollectionSchedule.Decide(Utc(10, 14, 45), Defaults, runs);

        await Assert.That(decision.WaitUntilUtc).IsEqualTo(NextScheduled);
    }

    [Test]
    public async Task Decide_NoRunsToday_RunsNow()
    {
        var decision = CollectionSchedule.Decide(Utc(9, 20), Defaults, []);

        await Assert.That(decision.RunNow).IsTrue();
    }
}
