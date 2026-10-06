using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;

namespace YoutubeStatKeeper.Service.Workers.Collection;

// run의 수명 주기를 관리한다: 시작(Running) → Fetch → Validate(이상 시 Aborted) → Apply(Succeeded) / 실패 시 Failed.
public class CollectionService(
    AppDbContext db,
    CollectionFetcher fetcher,
    CollectionApplier applier,
    IOptions<CollectionOptions> options,
    TimeProvider time,
    ILogger<CollectionService> logger)
{
    private const int SqliteConstraintUnique = 2067;

    // Scheduled는 오늘 성공한 run이 있으면 건너뛰고 null을 반환한다. Manual은 항상 실행한다.
    // allowShrink는 의도적인 대량 제외를 위해 소스 이상 가드를 1회 우회한다.
    public async Task<CollectionRun?> RunAsync(
        CollectionRunTrigger trigger,
        bool allowShrink = false,
        CancellationToken ct = default)
    {
        if (trigger is not (CollectionRunTrigger.Scheduled or CollectionRunTrigger.Manual))
            throw new ArgumentOutOfRangeException(nameof(trigger), trigger, "수집은 Scheduled 또는 Manual로만 시작할 수 있습니다.");

        var today = time.KstToday;

        if (trigger == CollectionRunTrigger.Scheduled && await db.CollectionRuns.AnyAsync(
                r => r.SnapshotDate == today && r.Status == CollectionRunStatus.Succeeded, ct))
        {
            logger.LogInformation("오늘 수집이 이미 존재합니다. 건너뜁니다.");
            return null;
        }

        var run = await StartRunAsync(today, trigger, ct);
        logger.LogInformation("{Date:yyyy-MM-dd} 수집을 시작합니다 (run {RunId}, {Trigger})", today, run.Id, trigger);

        try
        {
            var snapshot = await fetcher.FetchAsync(ct);

            var abortReason = SnapshotValidator.Validate(
                snapshot, await FindPreviousSucceededAsync(ct), options.Value.SourceShrinkThreshold, allowShrink);
            if (abortReason is not null)
            {
                await MarkAbortedAsync(run, snapshot, abortReason, ct);
                return run;
            }

            if (allowShrink)
                logger.LogWarning("소스 이상 가드를 우회합니다 (run {RunId})", run.Id);

            await applier.ApplyAsync(run, snapshot, ct);
        }
        catch (Exception ex)
        {
            await MarkFailedAsync(run.Id, ex);
            throw;
        }

        logger.LogInformation("수집 완료 (run {RunId}). 영상 {VideoCount}개 (신규 {NewVideos}, 메타데이터 변경 {VideoMetaChanges}), 채널 {ChannelCount}개 (신규 {NewChannels}, 메타데이터 변경 {ChannelMetaChanges}), 이용 불가 전이 {UnavailableTransitions}, 추적 제외 {UntrackedTransitions}, 쿼터 {QuotaUnits}유닛, 소요 {DurationSeconds:F1}초",
            run.Id, run.VideoCount, run.NewVideoCount, run.VideoMetadataChangeCount,
            run.ChannelCount, run.NewChannelCount, run.ChannelMetadataChangeCount,
            run.UnavailableTransitionCount, run.UntrackedTransitionCount,
            run.QuotaUnits, (run.FinishedAt!.Value - run.StartedAt).TotalSeconds);

        return run;
    }

    private async Task<CollectionRun> StartRunAsync(DateOnly today, CollectionRunTrigger trigger, CancellationToken ct)
    {
        var run = new CollectionRun
        {
            SnapshotDate = today,
            Trigger = trigger,
            Status = CollectionRunStatus.Running,
            StartedAt = time.UtcNow
        };
        db.CollectionRuns.Add(run);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteExtendedErrorCode: SqliteConstraintUnique })
        {
            // Running은 부분 유니크 인덱스로 하나만 허용된다.
            db.ChangeTracker.Clear();
            throw new CollectionAlreadyRunningException(ex);
        }

        return run;
    }

    private Task<CollectionRun?> FindPreviousSucceededAsync(CancellationToken ct) =>
        db.CollectionRuns
            .AsNoTracking()
            .Where(r => r.Status == CollectionRunStatus.Succeeded)
            .OrderByDescending(r => r.StartedAt)
            .FirstOrDefaultAsync(ct);

    private async Task MarkAbortedAsync(CollectionRun run, CollectionSnapshot snapshot, string reason, CancellationToken ct)
    {
        run.Status = CollectionRunStatus.Aborted;
        run.FinishedAt = time.UtcNow;
        run.Error = reason;
        run.SourceCount = snapshot.SourceIds.Count;
        run.VideoCount = snapshot.Videos.Count;
        run.QuotaUnits = snapshot.QuotaUnits;
        await db.SaveChangesAsync(ct);

        logger.LogWarning("소스 이상으로 수집을 중단했습니다 (run {RunId}): {Reason}. 의도한 변경이면 --collect-now --allow-shrink로 반영하세요.",
            run.Id, reason);
    }

    // 실패한 수집의 변경분은 버리고 run만 실패로 기록한다.
    private async Task MarkFailedAsync(int runId, Exception ex)
    {
        try
        {
            db.ChangeTracker.Clear();
            var run = await db.CollectionRuns.FindAsync([runId], CancellationToken.None);
            if (run is null)
                return;

            run.Status = CollectionRunStatus.Failed;
            run.FinishedAt = time.UtcNow;
            run.Error = ex is OperationCanceledException ? "취소됨" : $"{ex.GetType().Name}: {ex.Message}";
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception markEx)
        {
            logger.LogError(markEx, "run {RunId}를 실패로 기록하지 못했습니다", runId);
        }
    }
}
