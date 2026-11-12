using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using YoutubeStatKeeper.Service.Data;
using YoutubeStatKeeper.Service.Models;

namespace YoutubeStatKeeper.Service.Pipeline;

/// <summary>
/// 수집 결과를 DB에 반영하는 반영기입니다.
/// DB만 다루며, 수집 결과를 단일 트랜잭션으로 반영하고 run을 Succeeded로 끝냅니다.
/// 실패하면 트랜잭션 전체가 롤백되고 추적 중이던 변경분도 버려져, 다음 run이 같은 전이를 다시 감지합니다.
/// </summary>
/// <param name="dbContext">반영할 DB 컨텍스트.</param>
/// <param name="videoWriter">영상 쪽 기록기.</param>
/// <param name="channelWriter">채널 쪽 기록기.</param>
/// <param name="runStore">run의 성공을 기록할 run 저장소. 같은 DB 컨텍스트를 써서 반영과 한 트랜잭션에 묶입니다.</param>
/// <param name="logger">로거.</param>
public class Applier(
    AppDbContext dbContext,
    VideoWriter videoWriter,
    ChannelWriter channelWriter,
    RunStore runStore,
    ILogger<Applier> logger)
{
    /// <summary>
    /// 수집 결과를 반영하고 run을 집계와 함께 Succeeded로 끝냅니다.
    /// </summary>
    /// <param name="run">이번 run. 집계와 상태를 채웁니다.</param>
    /// <param name="fetchResult">반영할 수집 결과.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>커밋하면 완료되는 작업.</returns>
    /// <exception cref="RunAlreadyFinishedException">run이 더 이상 Running이 아닌 경우.</exception>
    public async Task ApplyAsync(Run run, FetchResult fetchResult, CancellationToken cancellationToken)
    {
        try
        {
            await ApplyInTransactionAsync(run, fetchResult, cancellationToken);
        }
        catch
        {
            // 롤백된 반영의 변경분을 버립니다(같은 DB 컨텍스트로 뒤따르는 run 실패 기록에 섞이지 않도록).
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>
    /// 트랜잭션 하나 안에서 수집 결과를 반영하고 run을 Succeeded로 끝냅니다. 예외로 끝나면 트랜잭션은 롤백됩니다.
    /// </summary>
    /// <param name="run">이번 run. 집계와 상태를 채웁니다.</param>
    /// <param name="fetchResult">반영할 수집 결과.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>커밋하면 완료되는 작업.</returns>
    private async Task ApplyInTransactionAsync(Run run, FetchResult fetchResult, CancellationToken cancellationToken)
    {
        await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // 영상과 채널을 반영합니다. 오늘자 통계는 이번에 반환된 대상의 것만 남습니다.
        UpsertResult videos = await videoWriter.UpsertAsync(fetchResult.Videos, run, cancellationToken);
        UpsertResult channels = await channelWriter.UpsertAsync(fetchResult.Channels, run, cancellationToken);
        int removedStats = videos.RemovedStatsCount + channels.RemovedStatsCount;
        if (removedStats > 0)
            logger.LogInformation("이번에 반환되지 않은 대상의 오늘자 통계 행 {Count}개를 제거했습니다.", removedStats);

        // 수집 결과가 정한 추적 상태를 적용합니다. 정해지지 않은 대상은 추적 제외가 됩니다.
        StatusChanges videoStatuses = await videoWriter.ApplyStatusesAsync(fetchResult.VideoStatuses, run, cancellationToken);
        StatusChanges channelStatuses = await channelWriter.ApplyStatusesAsync(fetchResult.ChannelStatuses, run, cancellationToken);
        int unavailable = videoStatuses.UnavailableCount + channelStatuses.UnavailableCount;
        int untracked = videoStatuses.UntrackedCount + channelStatuses.UntrackedCount;
        if (unavailable + untracked > 0)
            logger.LogInformation("상태 전이: 이용 불가 영상 {VideoUnavailable}개·채널 {ChannelUnavailable}개, 추적 제외 영상 {VideoUntracked}개·채널 {ChannelUntracked}개",
                videoStatuses.UnavailableCount, channelStatuses.UnavailableCount, videoStatuses.UntrackedCount, channelStatuses.UntrackedCount);

        // 모은 쓰기를 저장합니다.
        await dbContext.SaveChangesAsync(cancellationToken);

        // run을 집계와 함께 성공으로 끝내고 커밋합니다. run이 이미 정리됐으면 예외로 끝나 반영 전체가 롤백됩니다.
        var counts = new RunCounts(
            SourceCount: fetchResult.SourceIds.Count,
            VideoCount: fetchResult.Videos.Count,
            NewVideoCount: videos.NewCount,
            VideoMetadataChangeCount: videos.MetadataChangeCount,
            ChannelCount: fetchResult.ReferencedChannelIds.Count,
            NewChannelCount: channels.NewCount,
            ChannelMetadataChangeCount: channels.MetadataChangeCount,
            UnavailableTransitionCount: unavailable,
            UntrackedTransitionCount: untracked,
            QuotaUnits: fetchResult.QuotaUnits);
        await runStore.SucceedAsync(run, counts, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
