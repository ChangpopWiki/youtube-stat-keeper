using Microsoft.Extensions.Options;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Service.Workers.Collection;

namespace YoutubeStatKeeper.Service.Workers;

/// <summary>
/// 일일 수집 시각까지 기다렸다가 수집을 실행하는 상주 백그라운드 서비스입니다.
/// 판단은 <see cref="CollectionSchedule"/>에 맡기고 대기와 실행만 합니다.
/// 매 반복마다 DB의 run 기록으로 다시 판단하므로 재기동·즉시 수집 CLI와 상태를 공유합니다.
/// </summary>
/// <param name="scopeFactory">반복마다 DB 컨텍스트 범위를 만들 팩터리.</param>
/// <param name="options">수집 설정.</param>
/// <param name="time">현재 시각과 대기에 쓰는 시계.</param>
/// <param name="logger">로거.</param>
public class CollectionBackgroundService(
    IServiceScopeFactory scopeFactory,
    IOptions<CollectionOptions> options,
    TimeProvider time,
    ILogger<CollectionBackgroundService> logger)
    : BackgroundService
{
    // 판단 자체(DB 조회 등)가 실패했을 때 바로 반복하지 않도록 두는 간격
    private static readonly TimeSpan UnexpectedErrorDelay = TimeSpan.FromMinutes(1);

    /// <summary>
    /// 호스트가 시작될 때 호출하며, 여기서는 종료될 때까지 판단·대기·실행을 반복합니다.
    /// </summary>
    /// <param name="stoppingToken">호스트 종료 시 취소되는 토큰.</param>
    /// <returns>반복이 끝나면 완료되는 작업.</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // 다음 행동을 정합니다.
                ScheduleDecision decision = await DecideAsync(stoppingToken);

                // 기다려야 하나요?
                if (decision.WaitUntilUtc is { } waitUntilUtc)
                {
                    // 예 - 정해진 시각까지 기다린 뒤 다시 판단합니다.
                    TimeSpan delay = waitUntilUtc - time.UtcNow;
                    logger.LogInformation("다음 수집 확인: {WaitUntilUtc:yyyy-MM-dd HH:mm:ss} UTC ({Reason}), 남은 시간 {Delay}",
                        waitUntilUtc, decision.Reason, delay);
                    if (delay > TimeSpan.Zero)
                        await Task.Delay(delay, time, stoppingToken);
                    continue;
                }

                // 아니요 - 지금 수집합니다.
                await RunCollectionAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (CollectionAlreadyRunningException)
            {
                // 오늘이 아닌 날짜의 Running이 남아 있으면 판단이 이를 보지 못하므로, 여기서도 간격을 둡니다.
                logger.LogInformation("다른 수집이 실행 중이라 {Delay} 후 다시 판단합니다", CollectionSchedule.RunningRecheckDelay);
                try
                {
                    await Task.Delay(CollectionSchedule.RunningRecheckDelay, time, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
            catch (Exception ex)
            {
                // 판단이 실패하면 바로 반복하지 않도록 간격을 둡니다.
                logger.LogError(ex, "스케줄러에서 예상하지 못한 오류가 발생했습니다. {Delay} 후 다시 판단합니다.", UnexpectedErrorDelay);
                try
                {
                    await Task.Delay(UnexpectedErrorDelay, time, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    /// <summary>
    /// 오늘(KST) run 기록을 읽어 다음 행동을 정합니다.
    /// </summary>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>다음 행동.</returns>
    private async Task<ScheduleDecision> DecideAsync(CancellationToken cancellationToken)
    {
        // 현재 시각과 오늘(KST) 날짜를 구합니다.
        DateTime nowUtc = time.UtcNow;
        DateOnly todayKst = KstDate.DateOf(nowUtc);

        // 오늘 run 기록을 읽습니다.
        using IServiceScope scope = scopeFactory.CreateScope();
        var ledger = scope.ServiceProvider.GetRequiredService<CollectionRunLedger>();
        IReadOnlyList<CollectionRun> todayRuns = await ledger.ListOnAsync(todayKst, cancellationToken);

        // 기록으로 판단합니다.
        return CollectionSchedule.Decide(nowUtc, options.Value, todayRuns);
    }

    /// <summary>
    /// 새 범위에서 예약 수집을 한 번 실행합니다. 수집 실패는 로그만 남기고 삼킵니다.
    /// </summary>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>수집이 끝나면 완료되는 작업.</returns>
    private async Task RunCollectionAsync(CancellationToken cancellationToken)
    {
        using IServiceScope scope = scopeFactory.CreateScope();
        var collectionService = scope.ServiceProvider.GetRequiredService<CollectionService>();
        try
        {
            await collectionService.RunAsync(CollectionRunTrigger.Scheduled, cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is not CollectionAlreadyRunningException)
        {
            // run은 Failed로 기록되었습니다. 다음 판단에서 재시도 간격을 지킵니다.
            logger.LogError(ex, "수집이 실패했습니다. 재시도 간격 {RetryInterval} 후 다시 시도합니다.", options.Value.RetryInterval);
        }
    }
}
