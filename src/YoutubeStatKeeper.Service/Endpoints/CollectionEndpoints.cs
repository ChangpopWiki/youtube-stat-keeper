using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Service.Workers;

namespace YoutubeStatKeeper.Service.Endpoints;

public static class CollectionEndpoints
{
    internal const int DefaultRunLimit = 30;
    internal const int MaxRunLimit = 365;

    public static void MapCollectionEndpoints(this WebApplication app)
    {
        app.MapGet("/collection-runs", GetCollectionRuns);
        app.MapGet("/health", GetHealth);
    }

    private static async Task<IResult> GetCollectionRuns(int? limit, AppDbContext db, CancellationToken ct)
    {
        var take = Math.Clamp(limit ?? DefaultRunLimit, 1, MaxRunLimit);
        var runs = await db.CollectionRuns
            .AsNoTracking()
            .OrderByDescending(r => r.StartedAt)
            .ThenByDescending(r => r.Id)
            .Take(take)
            .ToListAsync(ct);

        return Results.Ok(runs.Select(CollectionRunResponse.From));
    }

    // 정상이면 200, 아니면 503. 판정 근거를 함께 반환한다.
    private static async Task<IResult> GetHealth(AppDbContext db, IOptions<CollectionOptions> options, CancellationToken ct)
    {
        var lastSucceeded = await db.CollectionRuns
            .AsNoTracking()
            .Where(r => r.Status == CollectionRunStatus.Succeeded)
            .OrderByDescending(r => r.SnapshotDate)
            .ThenByDescending(r => r.StartedAt)
            .FirstOrDefaultAsync(ct);

        var evaluation = CollectionHealth.Evaluate(DateTime.UtcNow, options.Value, lastSucceeded);
        var body = new HealthResponse(
            evaluation.Healthy ? "Healthy" : "Unhealthy",
            evaluation.Reason,
            evaluation.ExpectedSnapshotDate,
            lastSucceeded is null ? null : CollectionRunResponse.From(lastSucceeded));

        return Results.Json(body, statusCode: evaluation.Healthy ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
    }
}

public sealed record HealthResponse(
    string Status,
    string Reason,
    DateOnly ExpectedSnapshotDate,
    CollectionRunResponse? LastSucceededRun);
