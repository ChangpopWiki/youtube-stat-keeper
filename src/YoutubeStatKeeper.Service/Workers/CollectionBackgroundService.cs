using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Service.Workers.Collection;

namespace YoutubeStatKeeper.Service.Workers;

// 판단은 CollectionSchedule에 맡기고, 대기와 실행만 한다.
// 매 반복마다 DB의 run 기록으로 다시 판단하므로 재기동·즉시 수집 CLI와 상태를 공유한다.
public class CollectionBackgroundService(
    IServiceScopeFactory scopeFactory,
    IOptions<CollectionOptions> options,
    TimeProvider time,
    ILogger<CollectionBackgroundService> logger)
    : BackgroundService
{
    // 판단 자체(DB 조회 등)가 실패했을 때 바로 반복하지 않도록 두는 간격
    private static readonly TimeSpan UnexpectedErrorDelay = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var decision = await DecideAsync(stoppingToken);
                if (decision.WaitUntilUtc is { } waitUntilUtc)
                {
                    var delay = waitUntilUtc - time.UtcNow;
                    logger.LogInformation("다음 수집 확인: {WaitUntilUtc:yyyy-MM-dd HH:mm:ss} UTC ({Reason}), 남은 시간 {Delay}",
                        waitUntilUtc, decision.Reason, delay);
                    if (delay > TimeSpan.Zero)
                        await Task.Delay(delay, time, stoppingToken);
                    continue;
                }

                await RunCollectionAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (CollectionAlreadyRunningException)
            {
                // 오늘이 아닌 날짜의 Running이 남아 있으면 판단이 이를 보지 못하므로, 여기서도 간격을 둔다.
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

    private async Task<ScheduleDecision> DecideAsync(CancellationToken ct)
    {
        var nowUtc = time.UtcNow;
        var todayKst = KstDate.DateOf(nowUtc);

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var todayRuns = await db.CollectionRuns
            .AsNoTracking()
            .Where(r => r.SnapshotDate == todayKst)
            .ToListAsync(ct);

        return CollectionSchedule.Decide(nowUtc, options.Value, todayRuns);
    }

    private async Task RunCollectionAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var collectionService = scope.ServiceProvider.GetRequiredService<CollectionService>();
        try
        {
            await collectionService.RunAsync(CollectionRunTrigger.Scheduled, ct: ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is not CollectionAlreadyRunningException)
        {
            // run은 Failed로 기록되었다. 다음 판단에서 재시도 간격을 지킨다.
            logger.LogError(ex, "수집이 실패했습니다. 재시도 간격 {RetryInterval} 후 다시 시도합니다.", options.Value.RetryInterval);
        }
    }
}
