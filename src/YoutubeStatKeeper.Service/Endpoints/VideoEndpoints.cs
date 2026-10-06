using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Core.Data;

namespace YoutubeStatKeeper.Service.Endpoints;

public static class VideoEndpoints
{
    public static void MapVideoEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/videos");

        group.MapGet("/{videoId}", GetVideo);
        group.MapGet("/{videoId}/history", GetVideoHistory);
        group.MapGet("/{videoId}/metadata-history", GetVideoMetadataHistory);
        group.MapGet("/{videoId}/status-history", GetVideoStatusHistory);
    }

    private static async Task<Results<Ok<VideoResponse>, NotFound>> GetVideo(string videoId, AppDbContext db, CancellationToken ct)
    {
        var video = await db.Videos.AsNoTracking().FirstOrDefaultAsync(v => v.VideoId == videoId, ct);
        return video is null ? TypedResults.NotFound() : TypedResults.Ok(VideoResponse.From(video));
    }

    private static async Task<Ok<List<VideoStatsResponse>>> GetVideoHistory(
        string videoId,
        DateOnly? from,
        DateOnly? to,
        AppDbContext db,
        CancellationToken ct)
    {
        var query = db.VideoStatsDailies.AsNoTracking().Where(v => v.VideoId == videoId);

        if (from.HasValue)
            query = query.Where(v => v.SnapshotDate >= from.Value);
        if (to.HasValue)
            query = query.Where(v => v.SnapshotDate <= to.Value);

        var history = await query.OrderBy(v => v.SnapshotDate).ToListAsync(ct);
        return TypedResults.Ok(history.Select(VideoStatsResponse.From).ToList());
    }

    private static async Task<Ok<List<VideoMetadataResponse>>> GetVideoMetadataHistory(
        string videoId,
        AppDbContext db,
        CancellationToken ct)
    {
        var history = await db.VideoMetadataHistories
            .AsNoTracking()
            .Where(v => v.VideoId == videoId)
            .OrderByDescending(v => v.RecordedDate)
            .ThenByDescending(v => v.Id)
            .ToListAsync(ct);

        return TypedResults.Ok(history.Select(VideoMetadataResponse.From).ToList());
    }

    private static async Task<Ok<List<StatusHistoryResponse>>> GetVideoStatusHistory(
        string videoId,
        AppDbContext db,
        CancellationToken ct)
    {
        var history = await db.VideoStatusHistories
            .AsNoTracking()
            .Where(v => v.VideoId == videoId)
            .OrderByDescending(v => v.RecordedDate)
            .ThenByDescending(v => v.Id)
            .ToListAsync(ct);

        return TypedResults.Ok(history.Select(StatusHistoryResponse.From).ToList());
    }
}
