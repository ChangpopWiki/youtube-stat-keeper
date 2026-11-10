using Microsoft.Extensions.Logging.Abstractions;
using YoutubeStatKeeper.Service.Workers.Collection;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

/// <summary>
/// <see cref="RetryPolicy"/>의 재시도 동작을 검증하는 테스트입니다.
/// </summary>
public class RetryPolicyTests
{
    /// <summary>
    /// 시스템 시계를 쓰는 재시도 정책을 만듭니다.
    /// </summary>
    /// <returns>재시도 정책.</returns>
    private static RetryPolicy CreateRetryPolicy() => new(TimeProvider.System, NullLogger<RetryPolicy>.Instance);

    /// <summary>
    /// 첫 시도에 성공하면 그 결과를 돌려주는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ExecuteAsync_FirstTrySucceeds_ReturnsResult()
    {
        // Arrange
        // 재시도 정책을 준비합니다.
        var retryPolicy = CreateRetryPolicy();

        // Act
        // 바로 성공하는 호출을 실행합니다.
        int result = await retryPolicy.ExecuteAsync(() => Task.FromResult(42), CancellationToken.None);

        // Assert
        // 호출 결과가 그대로 와야 합니다.
        await Assert.That(result).IsEqualTo(42);
    }

    /// <summary>
    /// 실패하다가 성공하면 다시 시도해 결과를 돌려주는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ExecuteAsync_FailsThenSucceeds_RetriesAndReturnsResult()
    {
        // Arrange
        // 두 번 실패하고 세 번째에 성공하는 호출을 준비합니다.
        var retryPolicy = CreateRetryPolicy();
        int attempts = 0;

        // Act
        // 실행합니다.
        int result = await retryPolicy.ExecuteAsync(() =>
        {
            attempts++;
            if (attempts < 3) throw new InvalidOperationException("fail");
            return Task.FromResult(99);
        }, CancellationToken.None);

        // Assert
        // 세 번 시도해 결과를 받아야 합니다.
        await Assert.That(result).IsEqualTo(99);
        await Assert.That(attempts).IsEqualTo(3);
    }

    /// <summary>
    /// 재시도를 다 써도 실패하면 예외를 던지는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ExecuteAsync_AlwaysFails_ThrowsAfterRetries()
    {
        // Arrange
        // 재시도 정책을 준비합니다.
        var retryPolicy = CreateRetryPolicy();

        // Act & Assert
        // 항상 실패하는 호출은 예외로 끝나야 합니다.
        await Assert.That(async () =>
            await retryPolicy.ExecuteAsync<int>(() => throw new InvalidOperationException("always fail"), CancellationToken.None)
        ).ThrowsException();
    }

    /// <summary>
    /// 취소된 뒤에는 다시 시도하지 않는지 확인합니다.
    /// </summary>
    [Test]
    public async Task ExecuteAsync_Cancelled_DoesNotRetry()
    {
        // Arrange
        // 이미 취소된 토큰과 실패하는 호출을 준비합니다.
        var retryPolicy = CreateRetryPolicy();
        using var cancellationTokenSource = new CancellationTokenSource();
        cancellationTokenSource.Cancel();
        int attempts = 0;

        // Act
        // 실행하면 예외로 끝나야 합니다.
        await Assert.That(async () =>
            await retryPolicy.ExecuteAsync<int>(() =>
            {
                attempts++;
                throw new InvalidOperationException("fail");
            }, cancellationTokenSource.Token)
        ).ThrowsException();

        // Assert
        // 한 번만 시도해야 합니다.
        await Assert.That(attempts).IsEqualTo(1);
    }
}
