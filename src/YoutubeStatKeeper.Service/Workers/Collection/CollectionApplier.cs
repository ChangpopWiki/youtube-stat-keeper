using Microsoft.Extensions.Logging;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;

namespace YoutubeStatKeeper.Service.Workers.Collection;

// DB만 다룬다. 스냅샷을 단일 트랜잭션으로 반영하고 run을 Succeeded로 끝낸다.
// 실패하면 트랜잭션 전체가 롤백되어 다음 run이 같은 전이를 다시 감지한다.
public class CollectionApplier(
    AppDbContext db,
    VideoWriter videoWriter,
    ChannelWriter channelWriter,
    TimeProvider time,
    ILogger<CollectionApplier> logger)
{
    public async Task ApplyAsync(CollectionRun run, CollectionSnapshot snapshot, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var videos = await videoWriter.UpsertAsync(snapshot.Videos, run, ct);
        var videoUnavailable = await videoWriter.TransitionAsync(snapshot.MissingVideoIds, CollectionStatus.Unavailable, run, ct);

        var channels = await channelWriter.UpsertAsync(snapshot.Channels, run, ct);
        var channelUnavailable = await channelWriter.TransitionAsync(snapshot.MissingChannelIds, CollectionStatus.Unavailable, run, ct);

        var referencedChannelIds = snapshot.ReferencedChannelIds;
        var videoUntracked = await videoWriter.UntrackAllExceptAsync(snapshot.SourceIds.ToHashSet(), run, ct);
        var channelUntracked = await channelWriter.UntrackAllExceptAsync(referencedChannelIds, run, ct);

        if (videoUnavailable + channelUnavailable + videoUntracked + channelUntracked > 0)
            logger.LogInformation("상태 전이: 이용 불가 영상 {VideoUnavailable}개·채널 {ChannelUnavailable}개, 추적 제외 영상 {VideoUntracked}개·채널 {ChannelUntracked}개",
                videoUnavailable, channelUnavailable, videoUntracked, channelUntracked);

        run.SourceCount = snapshot.SourceIds.Count;
        run.QuotaUnits = snapshot.QuotaUnits;
        run.VideoCount = snapshot.Videos.Count;
        run.NewVideoCount = videos.NewCount;
        run.VideoMetadataChangeCount = videos.MetadataChangeCount;
        run.ChannelCount = referencedChannelIds.Count;
        run.NewChannelCount = channels.NewCount;
        run.ChannelMetadataChangeCount = channels.MetadataChangeCount;
        run.UnavailableTransitionCount = videoUnavailable + channelUnavailable;
        run.UntrackedTransitionCount = videoUntracked + channelUntracked;
        await db.SaveChangesAsync(ct);

        var removedStats = await videoWriter.RemoveStaleStatsAsync(run, ct)
            + await channelWriter.RemoveStaleStatsAsync(run, ct);
        if (removedStats > 0)
            logger.LogInformation("이번 run이 갱신하지 않은 오늘자 통계 행 {Count}개를 제거했습니다.", removedStats);

        run.Status = CollectionRunStatus.Succeeded;
        run.FinishedAt = time.UtcNow;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
