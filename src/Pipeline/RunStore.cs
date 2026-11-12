using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using YoutubeStatKeeper.Service.Data;
using YoutubeStatKeeper.Service.Models;

namespace YoutubeStatKeeper.Service.Pipeline;

/// <summary>
/// 수집 run 기록을 읽고 run의 상태 전이를 기록하는 run 저장소입니다. run 테이블은 이 클래스만 다룹니다.
/// run은 Running으로 시작해 Succeeded·Aborted·Failed 중 하나로 한 번만 끝납니다.
/// 종료는 그 run이 아직 Running일 때만 기록하므로, 다른 프로세스가 정리한 run이 뒤늦게 결과를 덮어쓰지 못합니다.
/// </summary>
/// <param name="dbContext">run을 읽고 쓸 DB 컨텍스트. 반영과 같은 트랜잭션에 참여합니다.</param>
/// <param name="time">시작·종료 시각에 쓰는 시계.</param>
/// <param name="logger">로거.</param>
public class RunStore(AppDbContext dbContext, TimeProvider time, ILogger<RunStore> logger)
{
    // SQLite 확장 오류 코드: SQLITE_CONSTRAINT_UNIQUE
    private const int SqliteConstraintUnique = 2067;

    // 실패 사유 문구
    private const string CancelledError = "취소됨";
    private const string InterruptedError = "프로세스 종료로 중단됨";

    /// <summary>
    /// 주어진 스냅숏 날짜의 run과, 날짜와 무관하게 실행 중인 run을 모두 읽습니다.
    /// 실행 중인 run은 다른 날짜의 것이어도 새 run 시작을 막으므로, 스케줄 판단에는 함께 필요합니다.
    /// </summary>
    /// <param name="snapshotDate">스냅숏 날짜(KST).</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>그 날짜의 run과 실행 중인 run 목록.</returns>
    public async Task<IReadOnlyList<Run>> ListOnDateOrRunningAsync(
        DateOnly snapshotDate, CancellationToken cancellationToken) =>
        await dbContext.Runs
            .AsNoTracking()
            .Where(r => r.SnapshotDate == snapshotDate || r.Status == RunStatus.Running)
            .ToListAsync(cancellationToken);

    /// <summary>
    /// 가장 최근 스냅숏 날짜의 성공 run을 찾습니다. 같은 날짜에 여럿이면 나중에 시작한 run을 고릅니다.
    /// </summary>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>마지막 성공 run. 없으면 null.</returns>
    public Task<Run?> FindLastSucceededAsync(CancellationToken cancellationToken) =>
        dbContext.Runs
            .AsNoTracking()
            .Where(r => r.Status == RunStatus.Succeeded)
            .OrderByDescending(r => r.SnapshotDate)
            .ThenByDescending(r => r.StartedAt)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// 최근에 시작한 run부터 주어진 수만큼 읽습니다.
    /// </summary>
    /// <param name="count">읽을 run 수.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>시작 시각 내림차순의 run 목록.</returns>
    public async Task<IReadOnlyList<Run>> ListRecentAsync(int count, CancellationToken cancellationToken) =>
        await dbContext.Runs
            .AsNoTracking()
            .OrderByDescending(r => r.StartedAt)
            .ThenByDescending(r => r.Id)
            .Take(count)
            .ToListAsync(cancellationToken);

    /// <summary>
    /// Running 상태의 run을 만들어 저장합니다.
    /// </summary>
    /// <param name="snapshotDate">스냅숏 날짜(KST).</param>
    /// <param name="trigger">run을 시작한 계기.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>저장한 run.</returns>
    /// <exception cref="RunAlreadyRunningException">다른 run이 이미 실행 중인 경우.</exception>
    public async Task<Run> StartAsync(
        DateOnly snapshotDate, RunTrigger trigger, CancellationToken cancellationToken)
    {
        // run을 추가합니다.
        var run = new Run
        {
            SnapshotDate = snapshotDate,
            Trigger = trigger,
            Status = RunStatus.Running,
            StartedAt = time.UtcNow
        };
        dbContext.Runs.Add(run);

        // 저장하고, 다른 run이 실행 중이면 예외를 던집니다.
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex)
            when (ex.InnerException is SqliteException { SqliteExtendedErrorCode: SqliteConstraintUnique })
        {
            // Running은 부분 유니크 인덱스로 하나만 허용됩니다.
            dbContext.ChangeTracker.Clear();
            throw new RunAlreadyRunningException(ex);
        }

        return run;
    }

    /// <summary>
    /// run을 집계와 함께 Succeeded로 끝냅니다. 반영과 같은 트랜잭션 안에서 호출합니다.
    /// </summary>
    /// <param name="run">이번 run. 기록한 값으로 다시 읽습니다.</param>
    /// <param name="counts">반영 결과 집계.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>기록하면 완료되는 작업.</returns>
    /// <exception cref="RunAlreadyFinishedException">run이 더 이상 Running이 아닌 경우.</exception>
    public async Task SucceedAsync(Run run, RunCounts counts, CancellationToken cancellationToken)
    {
        // 아직 Running일 때만 성공으로 바꿉니다.
        DateTime finishedAt = time.UtcNow;
        int finished = await RunningRun(run.Id).ExecuteUpdateAsync(
            setters => setters
                .SetProperty(r => r.Status, RunStatus.Succeeded)
                .SetProperty(r => r.FinishedAt, finishedAt)
                .SetProperty(r => r.SourceCount, counts.SourceCount)
                .SetProperty(r => r.VideoCount, counts.VideoCount)
                .SetProperty(r => r.NewVideoCount, counts.NewVideoCount)
                .SetProperty(r => r.VideoMetadataChangeCount, counts.VideoMetadataChangeCount)
                .SetProperty(r => r.ChannelCount, counts.ChannelCount)
                .SetProperty(r => r.NewChannelCount, counts.NewChannelCount)
                .SetProperty(r => r.ChannelMetadataChangeCount, counts.ChannelMetadataChangeCount)
                .SetProperty(r => r.UnavailableTransitionCount, counts.UnavailableTransitionCount)
                .SetProperty(r => r.UntrackedTransitionCount, counts.UntrackedTransitionCount)
                .SetProperty(r => r.QuotaUnits, counts.QuotaUnits),
            cancellationToken);

        // 기록이 반영됐는지 확인하고, 호출자가 가진 run을 기록한 값으로 맞춥니다.
        await ConfirmFinishedAsync(run, finished, cancellationToken);
    }

    /// <summary>
    /// 소스 이상으로 반영하지 않은 run을 사유와 판단 근거가 된 수와 함께 Aborted로 끝냅니다.
    /// </summary>
    /// <param name="run">이번 run. 기록한 값으로 다시 읽습니다.</param>
    /// <param name="fetchResult">반영하지 않은 수집 결과.</param>
    /// <param name="reason">중단 사유.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>기록하면 완료되는 작업.</returns>
    /// <exception cref="RunAlreadyFinishedException">run이 더 이상 Running이 아닌 경우.</exception>
    public async Task AbortAsync(
        Run run, FetchResult fetchResult, string reason, CancellationToken cancellationToken)
    {
        // 아직 Running일 때만 중단으로 바꿉니다.
        DateTime finishedAt = time.UtcNow;
        int finished = await RunningRun(run.Id).ExecuteUpdateAsync(
            setters => setters
                .SetProperty(r => r.Status, RunStatus.Aborted)
                .SetProperty(r => r.FinishedAt, finishedAt)
                .SetProperty(r => r.Error, reason)
                .SetProperty(r => r.SourceCount, fetchResult.SourceIds.Count)
                .SetProperty(r => r.VideoCount, fetchResult.Videos.Count)
                .SetProperty(r => r.QuotaUnits, fetchResult.QuotaUnits),
            cancellationToken);

        // 기록이 반영됐는지 확인하고, 호출자가 가진 run을 기록한 값으로 맞춥니다.
        await ConfirmFinishedAsync(run, finished, cancellationToken);
    }

    /// <summary>
    /// run을 Failed로 끝냅니다. 기록에 실패해도 예외를 던지지 않습니다.
    /// </summary>
    /// <param name="runId">실패한 run의 ID.</param>
    /// <param name="cause">실패 원인.</param>
    /// <returns>기록을 마치면 완료되는 작업.</returns>
    public async Task FailAsync(int runId, Exception cause)
    {
        try
        {
            // 아직 Running일 때만 실패로 바꿉니다(취소된 수집이어도 기록은 끝내도록 취소 토큰을 쓰지 않습니다).
            DateTime finishedAt = time.UtcNow;
            string error = cause is OperationCanceledException ? CancelledError : $"{cause.GetType().Name}: {cause.Message}";
            int failed = await RunningRun(runId).ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(r => r.Status, RunStatus.Failed)
                    .SetProperty(r => r.FinishedAt, finishedAt)
                    .SetProperty(r => r.Error, error),
                CancellationToken.None);

            // 이미 끝난 run이면 먼저 기록된 결과를 그대로 둡니다.
            if (failed == 0)
                logger.LogWarning("run {RunId}는 이미 끝난 상태라 실패로 기록하지 않았습니다", runId);
        }
        catch (Exception markException)
        {
            logger.LogError(markException, "run {RunId}를 실패로 기록하지 못했습니다", runId);
        }
    }

    /// <summary>
    /// 남아 있는 Running run을 모두 Failed로 끝냅니다.
    /// 프로세스가 비정상 종료되면 Running run이 남아 이후 run 시작을 막습니다(동시 실행 방지 인덱스).
    /// 상주 서비스가 기동할 때만 호출합니다. 즉시 수집이 호출하면 실행 중인 서비스의 run을 비정상 종료로 남은 것으로 잘못 정리합니다.
    /// </summary>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>정리한 run 수.</returns>
    public async Task<int> FailInterruptedAsync(CancellationToken cancellationToken)
    {
        // 남은 Running run을 모두 실패로 바꿉니다.
        DateTime finishedAt = time.UtcNow;
        int interrupted = await dbContext.Runs
            .Where(r => r.Status == RunStatus.Running)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(r => r.Status, RunStatus.Failed)
                    .SetProperty(r => r.FinishedAt, finishedAt)
                    .SetProperty(r => r.Error, InterruptedError),
                cancellationToken);

        // 정리한 run이 있으면 알립니다.
        if (interrupted > 0)
            logger.LogWarning("비정상 종료로 남은 수집 run {Count}개를 실패로 정리했습니다", interrupted);

        return interrupted;
    }

    /// <summary>
    /// 아직 Running인 경우에만 그 run을 고르는 쿼리를 만듭니다.
    /// </summary>
    /// <param name="runId">대상 run의 ID.</param>
    /// <returns>Running이면 그 run 하나, 아니면 빈 결과를 내는 쿼리.</returns>
    private IQueryable<Run> RunningRun(int runId) =>
        dbContext.Runs.Where(r => r.Id == runId && r.Status == RunStatus.Running);

    /// <summary>
    /// 종료 기록이 반영됐는지 확인하고, 호출자가 가진 run을 기록한 값으로 맞춥니다.
    /// </summary>
    /// <param name="run">종료를 기록한 run.</param>
    /// <param name="finished">종료 기록이 바꾼 행 수.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>다시 읽으면 완료되는 작업.</returns>
    /// <exception cref="RunAlreadyFinishedException">바뀐 행이 없는 경우.</exception>
    private async Task ConfirmFinishedAsync(Run run, int finished, CancellationToken cancellationToken)
    {
        // 바뀐 행이 없으면 다른 프로세스가 이미 끝낸 run이므로 실패합니다.
        if (finished == 0)
            throw new RunAlreadyFinishedException(run.Id);

        // 조건부 갱신은 추적 중인 엔티티를 바꾸지 않으므로 다시 읽습니다.
        await dbContext.Entry(run).ReloadAsync(cancellationToken);
    }
}
