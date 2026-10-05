using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Service.Workers;
using YoutubeStatKeeper.Service.Workers.Collection;

namespace YoutubeStatKeeper.Service.LegacyImport;

// 일회성: 마이그레이션 도입 이전(EnsureCreated) 스키마의 개발 DB를 새 스키마로 옮긴다.
// 절차와 근거는 docs/worklog/2026-10-redesign.md 참조. 이관 완료 후 삭제한다.
public partial class LegacyImporter(AppDbContext db, CollectionFetcher fetcher, ILogger<LegacyImporter> logger)
{
    [GeneratedRegex(@"(\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}) KST\]")]
    private static partial Regex LogTimestamp();

    public async Task ImportAsync(string legacyDbPath, CancellationToken ct)
    {
        if (!File.Exists(legacyDbPath))
            throw new FileNotFoundException("구 DB 파일이 없습니다.", legacyDbPath);

        if (await db.CollectionRuns.AnyAsync(ct) || await db.Videos.AnyAsync(ct) || await db.Channels.AnyAsync(ct))
            throw new InvalidOperationException("이관 대상 DB가 비어 있지 않습니다. 새 DB 파일 경로로 실행하세요.");

        await db.Database.OpenConnectionAsync(ct);
        try
        {
            // Microsoft.Data.Sqlite는 URI 파일명(?mode=ro)을 지원하지 않으므로, 원본 보호는 복사본을 넘기는 것으로 한다.
            // 이 클래스는 legacy.*를 읽기만 한다.
            await db.Database.ExecuteSqlRawAsync("ATTACH DATABASE {0} AS legacy", [Path.GetFullPath(legacyDbPath)], ct);

            await CopyAsync(legacyDbPath, ct);

            await db.Database.ExecuteSqlRawAsync("DETACH DATABASE legacy", ct);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }

        await BackfillNewFieldsAsync(ct);
    }

    private async Task CopyAsync(string legacyDbPath, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // 1. 구 데이터에 등장하는 모든 날짜마다 합성 run
        var dates = await db.Database.SqlQueryRaw<string>("""
            SELECT d AS "Value" FROM (
                SELECT snapshot_date AS d FROM legacy.video_stats_daily
                UNION SELECT snapshot_date FROM legacy.channel_stats_daily
                UNION SELECT recorded_date FROM legacy.video_metadata_history
                UNION SELECT recorded_date FROM legacy.channel_metadata_history
                UNION SELECT recorded_date FROM legacy.video_status_history
                UNION SELECT recorded_date FROM legacy.channel_status_history
                UNION SELECT date(updated_at, '+9 hours') FROM legacy.videos WHERE is_available = 0 OR is_tracked = 0
                UNION SELECT date(updated_at, '+9 hours') FROM legacy.channels WHERE is_available = 0 OR is_tracked = 0
            ) ORDER BY d
            """).ToListAsync(ct);

        var logTimes = ReadLastLogTimePerDate(legacyDbPath);
        foreach (var dateText in dates)
        {
            var date = DateOnly.ParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            var startedAt = logTimes.TryGetValue(date, out var kst)
                ? KstDate.KstToUtc(kst)
                : KstDate.KstToUtc(date.ToDateTime(TimeOnly.MinValue));
            db.CollectionRuns.Add(new CollectionRun
            {
                SnapshotDate = date,
                Trigger = CollectionRunTrigger.Imported,
                Status = CollectionRunStatus.Succeeded,
                StartedAt = startedAt,
                FinishedAt = startedAt,
                VideoCount = await db.Database.SqlQueryRaw<int>(
                    """SELECT COUNT(*) AS "Value" FROM legacy.video_stats_daily WHERE snapshot_date = {0}""", dateText).SingleAsync(ct),
                ChannelCount = await db.Database.SqlQueryRaw<int>(
                    """SELECT COUNT(*) AS "Value" FROM legacy.channel_stats_daily WHERE snapshot_date = {0}""", dateText).SingleAsync(ct),
            });
        }
        await db.SaveChangesAsync(ct);
        logger.LogInformation("합성 run {Count}개 생성: {Dates}", dates.Count, string.Join(", ", dates));

        // 2. 현재 상태 테이블 — 플래그 → status
        await ExecAsync("""
            INSERT INTO videos (video_id, title, channel_id, channel_title, published_at, duration, tags, description, category_id,
                                view_count, like_count, comment_count, status, updated_at)
            SELECT video_id, title, channel_id, channel_title, published_at, duration, tags, description, category_id,
                   view_count, like_count, comment_count,
                   CASE WHEN is_tracked = 0 THEN 'Untracked' WHEN is_available = 0 THEN 'Unavailable' ELSE 'Available' END,
                   updated_at
            FROM legacy.videos
            """, ct);
        await ExecAsync("""
            INSERT INTO channels (channel_id, title, description, custom_url, published_at,
                                  subscriber_count, view_count, video_count, status, updated_at)
            SELECT channel_id, title, description, custom_url, published_at,
                   subscriber_count, view_count, video_count,
                   CASE WHEN is_tracked = 0 THEN 'Untracked' WHEN is_available = 0 THEN 'Unavailable' ELSE 'Available' END,
                   updated_at
            FROM legacy.channels
            """, ct);

        // 3. 메타데이터 이력·일별 통계 — 날짜로 run 연결
        await ExecAsync("""
            INSERT INTO video_metadata_history (video_id, title, channel_id, channel_title, published_at, duration, tags,
                                                description, category_id, recorded_date, run_id)
            SELECT m.video_id, m.title, m.channel_id, m.channel_title, m.published_at, m.duration, m.tags,
                   m.description, m.category_id, m.recorded_date, r.id
            FROM legacy.video_metadata_history m JOIN collection_runs r ON r.snapshot_date = m.recorded_date
            ORDER BY m.id
            """, ct);
        await ExecAsync("""
            INSERT INTO channel_metadata_history (channel_id, title, description, custom_url, published_at, recorded_date, run_id)
            SELECT m.channel_id, m.title, m.description, m.custom_url, m.published_at, m.recorded_date, r.id
            FROM legacy.channel_metadata_history m JOIN collection_runs r ON r.snapshot_date = m.recorded_date
            ORDER BY m.id
            """, ct);
        await ExecAsync("""
            INSERT INTO video_stats_daily (video_id, snapshot_date, view_count, like_count, comment_count, run_id)
            SELECT s.video_id, s.snapshot_date, s.view_count, s.like_count, s.comment_count, r.id
            FROM legacy.video_stats_daily s JOIN collection_runs r ON r.snapshot_date = s.snapshot_date
            """, ct);
        await ExecAsync("""
            INSERT INTO channel_stats_daily (channel_id, snapshot_date, subscriber_count, view_count, video_count, run_id)
            SELECT s.channel_id, s.snapshot_date, s.subscriber_count, s.view_count, s.video_count, r.id
            FROM legacy.channel_stats_daily s JOIN collection_runs r ON r.snapshot_date = s.snapshot_date
            """, ct);

        // 4. 상태 이력 — 상태 이력 테이블이 중간에 추가되어 초기 상태가 기록되지 않았으므로 추론해 채운다.
        //    (a) 첫 메타데이터 스냅샷 날짜에 Available  (b) 구 이력 복사  (c) 마지막 이력 ≠ 현재 상태면 updated_at(KST) 날짜에 현재 상태
        await ExecAsync("""
            INSERT INTO video_status_history (video_id, status, recorded_date, run_id)
            SELECT f.video_id, 'Available', f.d, r.id
            FROM (SELECT video_id, MIN(recorded_date) AS d FROM legacy.video_metadata_history GROUP BY video_id) f
            JOIN collection_runs r ON r.snapshot_date = f.d
            ORDER BY f.d, f.video_id
            """, ct);
        await ExecAsync("""
            INSERT INTO channel_status_history (channel_id, status, recorded_date, run_id)
            SELECT f.channel_id, 'Available', f.d, r.id
            FROM (SELECT channel_id, MIN(recorded_date) AS d FROM legacy.channel_metadata_history GROUP BY channel_id) f
            JOIN collection_runs r ON r.snapshot_date = f.d
            ORDER BY f.d, f.channel_id
            """, ct);
        await ExecAsync("""
            INSERT INTO video_status_history (video_id, status, recorded_date, run_id)
            SELECT h.video_id, h.status, h.recorded_date, r.id
            FROM legacy.video_status_history h JOIN collection_runs r ON r.snapshot_date = h.recorded_date
            ORDER BY h.id
            """, ct);
        await ExecAsync("""
            INSERT INTO channel_status_history (channel_id, status, recorded_date, run_id)
            SELECT h.channel_id, h.status, h.recorded_date, r.id
            FROM legacy.channel_status_history h JOIN collection_runs r ON r.snapshot_date = h.recorded_date
            ORDER BY h.id
            """, ct);
        await ExecAsync("""
            INSERT INTO video_status_history (video_id, status, recorded_date, run_id)
            SELECT v.video_id, v.status, date(v.updated_at, '+9 hours'), r.id
            FROM videos v JOIN collection_runs r ON r.snapshot_date = date(v.updated_at, '+9 hours')
            WHERE v.status <> (SELECT h.status FROM video_status_history h WHERE h.video_id = v.video_id
                               ORDER BY h.recorded_date DESC, h.id DESC LIMIT 1)
            ORDER BY v.video_id
            """, ct);
        await ExecAsync("""
            INSERT INTO channel_status_history (channel_id, status, recorded_date, run_id)
            SELECT c.channel_id, c.status, date(c.updated_at, '+9 hours'), r.id
            FROM channels c JOIN collection_runs r ON r.snapshot_date = date(c.updated_at, '+9 hours')
            WHERE c.status <> (SELECT h.status FROM channel_status_history h WHERE h.channel_id = c.channel_id
                               ORDER BY h.recorded_date DESC, h.id DESC LIMIT 1)
            ORDER BY c.channel_id
            """, ct);

        await VerifyAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task VerifyAsync(CancellationToken ct)
    {
        string[] tables =
        [
            "videos", "channels", "video_metadata_history", "channel_metadata_history",
            "video_stats_daily", "channel_stats_daily"
        ];
        foreach (var table in tables)
        {
            var legacy = await CountAsync($"legacy.{table}", ct);
            var migrated = await CountAsync($"main.{table}", ct);
            logger.LogInformation("{Table}: 구 {Legacy} → 신 {Migrated}", table, legacy, migrated);
            if (legacy != migrated)
                throw new InvalidOperationException($"{table} 행 수 불일치: 구 {legacy}, 신 {migrated}");
        }

        logger.LogInformation("video_status_history: 구 {Legacy} → 신 {Migrated}",
            await CountAsync("legacy.video_status_history", ct), await CountAsync("main.video_status_history", ct));
        logger.LogInformation("channel_status_history: 구 {Legacy} → 신 {Migrated}",
            await CountAsync("legacy.channel_status_history", ct), await CountAsync("main.channel_status_history", ct));

        // 불변식: status = 상태 이력의 마지막 값
        var videoViolations = await db.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS "Value" FROM videos v
            WHERE v.status IS NOT (SELECT h.status FROM video_status_history h WHERE h.video_id = v.video_id
                                   ORDER BY h.recorded_date DESC, h.id DESC LIMIT 1)
            """).SingleAsync(ct);
        var channelViolations = await db.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS "Value" FROM channels c
            WHERE c.status IS NOT (SELECT h.status FROM channel_status_history h WHERE h.channel_id = c.channel_id
                                   ORDER BY h.recorded_date DESC, h.id DESC LIMIT 1)
            """).SingleAsync(ct);
        if (videoViolations > 0 || channelViolations > 0)
            throw new InvalidOperationException(
                $"status와 마지막 상태 이력이 다른 항목이 있습니다: 영상 {videoViolations}, 채널 {channelViolations}");
    }

    // 신규 필드는 구 DB에 없으므로 현재 값을 한 번 받아 현재 상태와 최신 메타데이터 스냅샷에 제자리 기록한다.
    // 일반 Apply로 처리하면 null → 값이 변경으로 감지되어 모든 영상에 가짜 메타데이터 이력이 생긴다.
    private async Task BackfillNewFieldsAsync(CancellationToken ct)
    {
        var snapshot = await fetcher.FetchAsync(ct);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var videos = await db.Videos.ToDictionaryAsync(v => v.VideoId, ct);
        var latestVideoHistory = await db.VideoMetadataHistories
            .Where(h => h.Id == db.VideoMetadataHistories.Where(x => x.VideoId == h.VideoId).Max(x => x.Id))
            .ToDictionaryAsync(h => h.VideoId, ct);

        var backfilledVideos = 0;
        foreach (var dto in snapshot.Videos)
        {
            if (!videos.TryGetValue(dto.VideoId, out var video))
                continue; // 구 DB에 없는 영상은 다음 정규 수집에서 신규로 들어온다.

            var history = latestVideoHistory[dto.VideoId];
            video.PrivacyStatus = history.PrivacyStatus = dto.PrivacyStatus;
            video.Embeddable = history.Embeddable = dto.Embeddable;
            video.MadeForKids = history.MadeForKids = dto.MadeForKids;
            video.RegionAllowed = history.RegionAllowed = dto.RegionAllowed;
            video.RegionBlocked = history.RegionBlocked = dto.RegionBlocked;
            video.IsAgeRestricted = history.IsAgeRestricted = dto.IsAgeRestricted;
            video.ScheduledStartAt = history.ScheduledStartAt = dto.ScheduledStartAt;
            video.ActualStartAt = history.ActualStartAt = dto.ActualStartAt;
            video.ActualEndAt = history.ActualEndAt = dto.ActualEndAt;
            backfilledVideos++;
        }

        var channels = await db.Channels.ToDictionaryAsync(c => c.ChannelId, ct);
        var backfilledChannels = 0;
        foreach (var dto in snapshot.Channels)
        {
            if (!channels.TryGetValue(dto.ChannelId, out var channel))
                continue;
            channel.HiddenSubscriberCount = dto.HiddenSubscriberCount;
            backfilledChannels++;
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        logger.LogInformation("신규 필드 백필: 영상 {Videos}/{TotalVideos}, 채널 {Channels}/{TotalChannels} (API 반환 영상 {Returned}개, 쿼터 {Quota}유닛)",
            backfilledVideos, videos.Count, backfilledChannels, channels.Count, snapshot.Videos.Count, snapshot.QuotaUnits);
    }

    // 구 collection.log(구 DB 옆 log/)에서 날짜별 마지막 성공 시각(KST). 그날 통계를 마지막으로 덮어쓴 실행이다.
    private Dictionary<DateOnly, DateTime> ReadLastLogTimePerDate(string legacyDbPath)
    {
        var logPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(legacyDbPath))!, "log", "collection.log");
        var result = new Dictionary<DateOnly, DateTime>();
        if (!File.Exists(logPath))
        {
            logger.LogWarning("collection.log가 없어 run 시각을 날짜 00:00 KST로 둡니다: {Path}", logPath);
            return result;
        }

        foreach (var line in File.ReadLines(logPath))
        {
            var match = LogTimestamp().Match(line);
            if (!match.Success)
                continue;
            var kst = DateTime.ParseExact(match.Groups[1].Value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            var date = DateOnly.FromDateTime(kst);
            if (!result.TryGetValue(date, out var existing) || kst > existing)
                result[date] = kst;
        }
        return result;
    }

    private Task<int> CountAsync(string table, CancellationToken ct) =>
        db.Database.SqlQueryRaw<int>("""SELECT COUNT(*) AS "Value" FROM """ + table).SingleAsync(ct);

    private Task<int> ExecAsync(string sql, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync(sql, ct);
}
