using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using YoutubeStatKeeper.Core.Models;

namespace YoutubeStatKeeper.Service.Workers.Collection;

/// <summary>
/// 수집 run 하나를 처음부터 끝까지 진행하는 서비스입니다.
/// 시작(Running) → Fetch → Validate(이상 시 Aborted) → Apply(Succeeded) 순서로 진행하고, 실패하면 Failed로 기록합니다.
/// </summary>
/// <param name="ledger">run 기록을 읽고 상태 전이를 기록할 원장.</param>
/// <param name="fetcher">스냅숏 수집기.</param>
/// <param name="applier">스냅숏 반영기.</param>
/// <param name="options">수집 설정.</param>
/// <param name="time">시각과 오늘 날짜에 쓰는 시계.</param>
/// <param name="logger">로거.</param>
public class CollectionService(
    CollectionRunLedger ledger,
    CollectionFetcher fetcher,
    CollectionApplier applier,
    IOptions<CollectionOptions> options,
    TimeProvider time,
    ILogger<CollectionService> logger)
{
    /// <summary>
    /// 수집 run을 한 번 실행합니다.
    /// Scheduled는 오늘 성공한 run이 있으면 건너뜁니다. Manual은 항상 실행합니다.
    /// </summary>
    /// <param name="trigger">run을 시작한 계기.</param>
    /// <param name="allowShrink">True면 의도적인 대량 제외를 위해 소스 이상 가드를 1회 우회하고, false면 가드를 적용합니다.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>실행한 run. 건너뛰었으면 null.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="trigger"/>가 Scheduled나 Manual이 아닌 경우.</exception>
    /// <exception cref="CollectionAlreadyRunningException">다른 run이 이미 실행 중인 경우.</exception>
    public async Task<CollectionRun?> RunAsync(
        CollectionRunTrigger trigger,
        bool allowShrink = false,
        CancellationToken cancellationToken = default)
    {
        // 수집을 시작할 수 없는 계기면 실패합니다(Imported는 이관 데이터에만 쓰므로).
        if (trigger is not (CollectionRunTrigger.Scheduled or CollectionRunTrigger.Manual))
            throw new ArgumentOutOfRangeException(nameof(trigger), trigger, "수집은 Scheduled 또는 Manual로만 시작할 수 있습니다.");

        // 예약 수집인데 오늘 이미 성공했으면 건너뜁니다(중복 수집되지 않도록).
        DateOnly today = time.KstToday;
        if (trigger == CollectionRunTrigger.Scheduled && await ledger.HasSucceededOnAsync(today, cancellationToken))
        {
            logger.LogInformation("오늘 수집이 이미 존재합니다. 건너뜁니다.");
            return null;
        }

        // run을 시작합니다.
        CollectionRun run = await ledger.StartAsync(today, trigger, cancellationToken);
        logger.LogInformation("{Date:yyyy-MM-dd} 수집을 시작합니다 (run {RunId}, {Trigger})", today, run.Id, trigger);

        // 수집·검증·반영하고, 실패하면 run을 실패로 기록합니다.
        try
        {
            CollectionSnapshot snapshot = await fetcher.FetchAsync(cancellationToken);

            // 소스 이상이면 반영하지 않고 중단합니다(상태 이력이 오염되지 않도록).
            CollectionRun? lastSucceeded = await ledger.FindLastSucceededAsync(cancellationToken);
            string? abortReason = SnapshotValidator.Validate(
                snapshot, lastSucceeded, options.Value.SourceShrinkThreshold, allowShrink);
            if (abortReason is not null)
            {
                // 중단을 기록하고 우회 방법을 함께 알립니다.
                await ledger.AbortAsync(run, snapshot, abortReason, cancellationToken);
                logger.LogWarning("소스 이상으로 수집을 중단했습니다 (run {RunId}): {Reason}. 의도한 변경이면 --collect-now --allow-shrink로 반영하세요.",
                    run.Id, abortReason);
                return run;
            }

            // 가드를 우회했으면 경고 로그로 남겨 둡니다.
            if (allowShrink)
                logger.LogWarning("소스 이상 가드를 우회합니다 (run {RunId})", run.Id);

            // 스냅숏을 반영하고 run을 성공으로 끝냅니다.
            await applier.ApplyAsync(run, snapshot, cancellationToken);
        }
        catch (Exception ex)
        {
            await ledger.FailAsync(run.Id, ex);
            throw;
        }

        // 결과를 남깁니다.
        TimeSpan duration = run.FinishedAt.GetValueOrDefault(time.UtcNow) - run.StartedAt;
        logger.LogInformation("수집 완료 (run {RunId}). 영상 {VideoCount}개 (신규 {NewVideos}, 메타데이터 변경 {VideoMetaChanges}), 채널 {ChannelCount}개 (신규 {NewChannels}, 메타데이터 변경 {ChannelMetaChanges}), 이용 불가 전이 {UnavailableTransitions}, 추적 제외 {UntrackedTransitions}, 쿼터 {QuotaUnits}유닛, 소요 {DurationSeconds:F1}초",
            run.Id, run.VideoCount, run.NewVideoCount, run.VideoMetadataChangeCount,
            run.ChannelCount, run.NewChannelCount, run.ChannelMetadataChangeCount,
            run.UnavailableTransitionCount, run.UntrackedTransitionCount,
            run.QuotaUnits, duration.TotalSeconds);

        return run;
    }
}
