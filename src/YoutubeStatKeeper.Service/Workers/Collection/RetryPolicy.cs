using Microsoft.Extensions.Logging;

namespace YoutubeStatKeeper.Service.Workers.Collection;

/// <summary>
/// 실패한 호출을 지수 백오프로 다시 시도하는 재시도 정책입니다.
/// </summary>
/// <param name="time">대기에 쓰는 시계.</param>
/// <param name="logger">로거.</param>
public class RetryPolicy(TimeProvider time, ILogger<RetryPolicy> logger)
{
    // 최대 시도 횟수와 간격
    private const int MaxRetries = 3;
    private static readonly TimeSpan InitialDelay = TimeSpan.FromSeconds(1);

    /// <summary>
    /// 호출을 실행하고, 실패하면 간격을 두 배씩 늘리며 다시 시도합니다. 마지막 시도의 예외는 그대로 던집니다.
    /// </summary>
    /// <typeparam name="T">호출 결과 형식.</typeparam>
    /// <param name="action">실행할 호출.</param>
    /// <param name="cancellationToken">취소 토큰. 취소되면 재시도하지 않습니다.</param>
    /// <returns>호출 결과.</returns>
    public async Task<T> ExecuteAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        // 마지막 시도 전까지는 실패하면 기다렸다가 다시 시도하고, 마지막 시도나 취소 뒤의 실패는 그대로 던집니다.
        TimeSpan delay = InitialDelay;
        for (int attempt = 1; attempt <= MaxRetries; attempt++)
        {
            try
            {
                return await action();
            }
            catch (Exception ex) when (attempt < MaxRetries && cancellationToken.IsCancellationRequested is false)
            {
                logger.LogWarning(ex, "시도 {Attempt} 실패. {Delay} 후 재시도합니다...", attempt, delay);
                await Task.Delay(delay, time, cancellationToken);
                delay *= 2;
            }
        }

        // 반복문은 성공해 반환하거나 마지막 시도의 예외를 던지며 끝나므로 여기에 오지 않습니다.
        // 컴파일러가 반환 경로를 요구해서 둡니다.
        return await action();
    }
}
