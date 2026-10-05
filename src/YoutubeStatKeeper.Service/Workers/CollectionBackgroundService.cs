using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Service.Workers.Collection;

namespace YoutubeStatKeeper.Service.Workers;

public class CollectionBackgroundService(
    IServiceScopeFactory scopeFactory,
    ILogger<CollectionBackgroundService> logger,
    IConfiguration configuration)
    : BackgroundService
{
    private const int MaxCollectionAttempts = 3;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var timeKst = ResolveTimeKst();

        while (!stoppingToken.IsCancellationRequested)
        {
            var nowUtc = DateTime.UtcNow;
            var nextRunUtc = CalculateNextRunUtc(nowUtc, timeKst);

            var shouldRunNow = await ShouldRunImmediatelyAsync(nowUtc, timeKst, stoppingToken);

            if (!shouldRunNow)
            {
                var delay = nextRunUtc - nowUtc;
                logger.LogInformation("다음 수집 예정 시각: {NextRunUtc:yyyy-MM-dd HH:mm:ss} UTC (KST {TimeKst}), 남은 시간 {Delay}", nextRunUtc, timeKst, delay);

                try
                {
                    await Task.Delay(delay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }

            try
            {
                await RunCollectionWithRetryAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "수집이 {MaxAttempts}회 시도 후 실패했습니다. 다음 예정 시각에 재시도합니다.", MaxCollectionAttempts);
            }

            if (!stoppingToken.IsCancellationRequested)
            {
                var nextScheduledUtc = CalculateNextRunUtc(DateTime.UtcNow, timeKst);
                var waitTime = nextScheduledUtc - DateTime.UtcNow;
                if (waitTime > TimeSpan.Zero)
                {
                    try
                    {
                        await Task.Delay(waitTime, stoppingToken);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }
        }
    }

    private string ResolveTimeKst()
    {
        var kst = configuration["Collection:TimeKst"];
        return string.IsNullOrWhiteSpace(kst) ? "00:00" : kst;
    }

    private async Task<bool> ShouldRunImmediatelyAsync(DateTime nowUtc, string timeKst, CancellationToken ct)
    {
        if (!TimeSpan.TryParse(timeKst, out var kstTime))
            return false;

        var nowKst = KstDate.UtcToKst(nowUtc);
        var scheduledKstToday = nowKst.Date.Add(kstTime);
        if (nowKst < scheduledKstToday)
            return false;

        var kstToday = DateOnly.FromDateTime(nowKst);
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var succeeded = await db.CollectionRuns.AnyAsync(
            r => r.SnapshotDate == kstToday && r.Status == CollectionRunStatus.Succeeded, ct);
        return !succeeded;
    }

    private async Task RunCollectionWithRetryAsync(CancellationToken ct)
    {
        var delay = TimeSpan.FromSeconds(30);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await RunCollectionAsync(ct);
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (attempt < MaxCollectionAttempts)
            {
                logger.LogWarning(ex, "수집 시도 {Attempt}/{MaxAttempts} 실패. {Delay} 후 전체 수집을 재시도합니다...", attempt, MaxCollectionAttempts, delay);
                await Task.Delay(delay, ct);
                delay *= 2;
            }
        }
    }

    private async Task RunCollectionAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var collectionService = scope.ServiceProvider.GetRequiredService<CollectionService>();
        await collectionService.RunAsync(ct: ct);
    }

    internal static DateTime CalculateNextRunUtc(DateTime nowUtc, string timeKst)
    {
        if (!TimeSpan.TryParse(timeKst, out var kstTime))
            kstTime = TimeSpan.Zero;

        var nowKst = KstDate.UtcToKst(nowUtc);
        var scheduledKstToday = nowKst.Date.Add(kstTime);
        DateTime nextKst = nowKst < scheduledKstToday ? scheduledKstToday : scheduledKstToday.AddDays(1);
        return KstDate.KstToUtc(nextKst);
    }
}
