using Microsoft.Extensions.Logging;

namespace YoutubeStatKeeper.Service.Workers.Collection;

public class RetryPolicy
{
    private const int MaxRetries = 3;

    private readonly ILogger<RetryPolicy> _logger;

    public RetryPolicy(ILogger<RetryPolicy> logger)
    {
        _logger = logger;
    }

    public async Task<T> ExecuteAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        var delay = TimeSpan.FromSeconds(1);
        for (var attempt = 1; attempt <= MaxRetries; attempt++)
        {
            try
            {
                return await action();
            }
            catch (Exception ex) when (attempt < MaxRetries && !ct.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "시도 {Attempt} 실패. {Delay} 후 재시도합니다...", attempt, delay);
                await Task.Delay(delay, ct);
                delay *= 2;
            }
        }

        return await action();
    }
}
