using Microsoft.Extensions.Logging.Abstractions;
using YoutubeStatKeeper.Service.Workers.Collection;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

public class RetryPolicyTests
{
    private static RetryPolicy CreateRetryPolicy() => new(TimeProvider.System, NullLogger<RetryPolicy>.Instance);

    [Test]
    public async Task RetryAsync_SucceedsFirstTry()
    {
        var svc = CreateRetryPolicy();
        var result = await svc.ExecuteAsync(() => Task.FromResult(42), CancellationToken.None);
        await Assert.That(result).IsEqualTo(42);
    }

    [Test]
    public async Task RetryAsync_RetriesThenSucceeds()
    {
        var svc = CreateRetryPolicy();
        var attempts = 0;
        var result = await svc.ExecuteAsync(() =>
        {
            attempts++;
            if (attempts < 3) throw new InvalidOperationException("fail");
            return Task.FromResult(99);
        }, CancellationToken.None);

        await Assert.That(result).IsEqualTo(99);
        await Assert.That(attempts).IsEqualTo(3);
    }

    [Test]
    public async Task RetryAsync_ExhaustsRetries_Throws()
    {
        var svc = CreateRetryPolicy();
        await Assert.That(async () =>
            await svc.ExecuteAsync<int>(() => throw new InvalidOperationException("always fail"), CancellationToken.None)
        ).ThrowsException();
    }

    [Test]
    public async Task RetryAsync_Cancelled_DoesNotRetry()
    {
        var svc = CreateRetryPolicy();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var attempts = 0;
        await Assert.That(async () =>
            await svc.ExecuteAsync<int>(() =>
            {
                attempts++;
                throw new InvalidOperationException("fail");
            }, cts.Token)
        ).ThrowsException();

        await Assert.That(attempts).IsEqualTo(1);
    }
}
