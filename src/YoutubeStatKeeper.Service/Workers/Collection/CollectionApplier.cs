using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;

namespace YoutubeStatKeeper.Service.Workers.Collection;

/// <summary>
/// 수집 스냅숏을 DB에 반영하는 반영기입니다.
/// DB만 다루며, 스냅숏을 단일 트랜잭션으로 반영하고 run을 Succeeded로 끝냅니다.
/// 실패하면 트랜잭션 전체가 롤백되어 다음 run이 같은 전이를 다시 감지합니다.
/// </summary>
/// <param name="dbContext">반영할 DB 컨텍스트.</param>
/// <param name="videoWriter">영상 쪽 기록기.</param>
/// <param name="channelWriter">채널 쪽 기록기.</param>
/// <param name="ledger">run의 성공을 기록할 원장. 같은 DB 컨텍스트를 써서 반영과 한 트랜잭션에 묶입니다.</param>
/// <param name="logger">로거.</param>
public class CollectionApplier(
    AppDbContext dbContext,
    VideoWriter videoWriter,
    ChannelWriter channelWriter,
    CollectionRunLedger ledger,
    ILogger<CollectionApplier> logger)
{
    /// <summary>
    /// 스냅숏을 반영하고 run을 집계와 함께 Succeeded로 끝냅니다.
    /// </summary>
    /// <param name="run">이번 run. 집계와 상태를 채웁니다.</param>
    /// <param name="snapshot">반영할 스냅숏.</param>
    /// <param name="cancellationToken">취소 토큰.</param>
    /// <returns>커밋하면 완료되는 작업.</returns>
    /// <exception cref="CollectionRunSupersededException">run이 더 이상 Running이 아닌 경우.</exception>
    public async Task ApplyAsync(CollectionRun run, CollectionSnapshot snapshot, CancellationToken cancellationToken)
    {
        await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // 영상을 반영하고, 반환되지 않은 영상을 이용 불가로 바꿉니다.
        UpsertResult videos = await videoWriter.UpsertAsync(snapshot.Videos, run, cancellationToken);
        int videoUnavailable = await videoWriter.TransitionAsync(
            snapshot.MissingVideoIds, CollectionStatus.Unavailable, run, cancellationToken);

        // 채널을 반영하고, 반환되지 않은 채널을 이용 불가로 바꿉니다.
        UpsertResult channels = await channelWriter.UpsertAsync(snapshot.Channels, run, cancellationToken);
        int channelUnavailable = await channelWriter.TransitionAsync(
            snapshot.MissingChannelIds, CollectionStatus.Unavailable, run, cancellationToken);

        // 소스에서 빠진 영상과 더 이상 참조되지 않는 채널을 추적 제외로 바꿉니다.
        IReadOnlySet<string> referencedChannelIds = snapshot.ReferencedChannelIds;
        int videoUntracked = await videoWriter.UntrackAllExceptAsync(snapshot.SourceIds.ToHashSet(), run, cancellationToken);
        int channelUntracked = await channelWriter.UntrackAllExceptAsync(referencedChannelIds, run, cancellationToken);
        if (videoUnavailable + channelUnavailable + videoUntracked + channelUntracked > 0)
            logger.LogInformation("상태 전이: 이용 불가 영상 {VideoUnavailable}개·채널 {ChannelUnavailable}개, 추적 제외 영상 {VideoUntracked}개·채널 {ChannelUntracked}개",
                videoUnavailable, channelUnavailable, videoUntracked, channelUntracked);

        // 모은 쓰기를 저장합니다(뒤따르는 삭제가 이번 run이 쓴 행을 구별할 수 있도록).
        await dbContext.SaveChangesAsync(cancellationToken);

        // 이번 run이 쓰지 않은 오늘자 통계 행을 지웁니다.
        int removedStats = await videoWriter.RemoveStaleStatsAsync(run, cancellationToken)
            + await channelWriter.RemoveStaleStatsAsync(run, cancellationToken);
        if (removedStats > 0)
            logger.LogInformation("이번 run이 갱신하지 않은 오늘자 통계 행 {Count}개를 제거했습니다.", removedStats);

        // run을 집계와 함께 성공으로 끝내고 커밋합니다. run이 이미 정리됐으면 예외로 끝나 반영 전체가 롤백됩니다.
        var counts = new CollectionRunCounts(
            SourceCount: snapshot.SourceIds.Count,
            VideoCount: snapshot.Videos.Count,
            NewVideoCount: videos.NewCount,
            VideoMetadataChangeCount: videos.MetadataChangeCount,
            ChannelCount: referencedChannelIds.Count,
            NewChannelCount: channels.NewCount,
            ChannelMetadataChangeCount: channels.MetadataChangeCount,
            UnavailableTransitionCount: videoUnavailable + channelUnavailable,
            UntrackedTransitionCount: videoUntracked + channelUntracked,
            QuotaUnits: snapshot.QuotaUnits);
        await ledger.SucceedAsync(run, counts, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
