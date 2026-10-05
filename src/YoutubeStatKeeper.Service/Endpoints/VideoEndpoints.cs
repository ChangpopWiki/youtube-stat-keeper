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

    private static async Task<IResult> GetVideo(string videoId, AppDbContext db, CancellationToken ct)
    {
        var video = await db.Videos.FindAsync([videoId], ct);
        return video is null ? Results.NotFound() : Results.Ok(video);
    }

    private static async Task<IResult> GetVideoHistory(
        string videoId,
        DateOnly? from,
        DateOnly? to,
        AppDbContext db,
        CancellationToken ct)
    {
        var query = db.VideoStatsDailies
            .Where(v => v.VideoId == videoId)
            .OrderBy(v => v.SnapshotDate)
            .AsQueryable();

        if (from.HasValue)
            query = query.Where(v => v.SnapshotDate >= from.Value);
        if (to.HasValue)
            query = query.Where(v => v.SnapshotDate <= to.Value);

        var history = await query.ToListAsync(ct);
        return Results.Ok(history);
    }

    private static async Task<IResult> GetVideoMetadataHistory(
        string videoId,
        AppDbContext db,
        CancellationToken ct)
    {
        var history = await db.VideoMetadataHistories
            .Where(v => v.VideoId == videoId)
            .OrderByDescending(v => v.RecordedDate)
            .ThenByDescending(v => v.Id)
            .ToListAsync(ct);

        return Results.Ok(history);
    }

    private static async Task<IResult> GetVideoStatusHistory(
        string videoId,
        AppDbContext db,
        CancellationToken ct)
    {
        var history = await db.VideoStatusHistories
            .Where(v => v.VideoId == videoId)
            .OrderByDescending(v => v.RecordedDate)
            .ThenByDescending(v => v.Id)
            .ToListAsync(ct);

        return Results.Ok(history);
    }
}
