using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Core.Data;

namespace YoutubeStatKeeper.Service.Endpoints;

public static class ChannelEndpoints
{
    public static void MapChannelEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/channels");

        group.MapGet("/{channelId}", GetChannel);
        group.MapGet("/{channelId}/history", GetChannelHistory);
        group.MapGet("/{channelId}/metadata-history", GetChannelMetadataHistory);
        group.MapGet("/{channelId}/status-history", GetChannelStatusHistory);
    }

    private static async Task<Results<Ok<ChannelResponse>, NotFound>> GetChannel(string channelId, AppDbContext db, CancellationToken ct)
    {
        var channel = await db.Channels.AsNoTracking().FirstOrDefaultAsync(c => c.ChannelId == channelId, ct);
        return channel is null ? TypedResults.NotFound() : TypedResults.Ok(ChannelResponse.From(channel));
    }

    private static async Task<Ok<List<ChannelStatsResponse>>> GetChannelHistory(
        string channelId,
        DateOnly? from,
        DateOnly? to,
        AppDbContext db,
        CancellationToken ct)
    {
        var query = db.ChannelStatsDailies.AsNoTracking().Where(c => c.ChannelId == channelId);

        if (from.HasValue)
            query = query.Where(c => c.SnapshotDate >= from.Value);
        if (to.HasValue)
            query = query.Where(c => c.SnapshotDate <= to.Value);

        var history = await query.OrderBy(c => c.SnapshotDate).ToListAsync(ct);
        return TypedResults.Ok(history.Select(ChannelStatsResponse.From).ToList());
    }

    private static async Task<Ok<List<ChannelMetadataResponse>>> GetChannelMetadataHistory(
        string channelId,
        AppDbContext db,
        CancellationToken ct)
    {
        var history = await db.ChannelMetadataHistories
            .AsNoTracking()
            .Where(c => c.ChannelId == channelId)
            .OrderByDescending(c => c.RecordedDate)
            .ThenByDescending(c => c.Id)
            .ToListAsync(ct);

        return TypedResults.Ok(history.Select(ChannelMetadataResponse.From).ToList());
    }

    private static async Task<Ok<List<StatusHistoryResponse>>> GetChannelStatusHistory(
        string channelId,
        AppDbContext db,
        CancellationToken ct)
    {
        var history = await db.ChannelStatusHistories
            .AsNoTracking()
            .Where(c => c.ChannelId == channelId)
            .OrderByDescending(c => c.RecordedDate)
            .ThenByDescending(c => c.Id)
            .ToListAsync(ct);

        return TypedResults.Ok(history.Select(StatusHistoryResponse.From).ToList());
    }
}
