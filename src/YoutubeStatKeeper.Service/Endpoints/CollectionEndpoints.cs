using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using YoutubeStatKeeper.Core.Data;
using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Service.Workers;
using YoutubeStatKeeper.Service.Workers.Collection;

namespace YoutubeStatKeeper.Service.Endpoints;

/// <summary>
/// 수집 run 목록과 수집 상태 점검 API입니다.
/// </summary>
public static class CollectionEndpoints
{
    /// <summary>
    /// run 목록 요청에 limit가 없을 때 돌려줄 run 수입니다.
    /// </summary>
    internal const int DefaultRunLimit = 30;

    /// <summary>
    /// run 목록 요청의 limit 상한입니다.
    /// </summary>
    internal const int MaxRunLimit = 365;

    /// <summary>
    /// 수집 관련 엔드포인트를 연결합니다.
    /// </summary>
    /// <param name="app">웹 앱.</param>
    public static void MapCollectionEndpoints(this WebApplication app)
    {
        app.MapGet("/collection-runs", GetCollectionRunsAsync);
        app.MapGet("/health", GetHealthAsync);
    }

    /// <summary>
    /// GET /collection-runs 요청을 처리하며, 최근 run을 시작 시각 내림차순으로 돌려줍니다.
    /// </summary>
    /// <param name="limit">돌려줄 run 수. 1에서 <see cref="MaxRunLimit"/> 사이로 맞춥니다.</param>
    /// <param name="dbContext">DB 컨텍스트.</param>
    /// <param name="cancellationToken">요청 취소 토큰.</param>
    /// <returns>run 목록.</returns>
    private static async Task<Ok<List<CollectionRunResponse>>> GetCollectionRunsAsync(
        int? limit, AppDbContext dbContext, CancellationToken cancellationToken)
    {
        // 요청 수를 범위 안으로 맞춰 최근 run을 읽습니다.
        int take = Math.Clamp(limit ?? DefaultRunLimit, 1, MaxRunLimit);
        List<CollectionRun> runs = await dbContext.CollectionRuns
            .AsNoTracking()
            .OrderByDescending(r => r.StartedAt)
            .ThenByDescending(r => r.Id)
            .Take(take)
            .ToListAsync(cancellationToken);

        // 응답으로 바꿉니다.
        return TypedResults.Ok(runs.Select(CollectionRunResponse.From).ToList());
    }

    /// <summary>
    /// GET /health 요청을 처리하며, 수집이 스케줄을 따라오는지 판정 근거와 함께 돌려줍니다.
    /// </summary>
    /// <param name="ledger">run 기록을 읽을 원장.</param>
    /// <param name="options">수집 설정.</param>
    /// <param name="time">현재 시각에 쓰는 시계.</param>
    /// <param name="cancellationToken">요청 취소 토큰.</param>
    /// <returns>정상이면 200, 아니면 503 응답.</returns>
    private static async Task<JsonHttpResult<HealthResponse>> GetHealthAsync(
        CollectionRunLedger ledger, IOptions<CollectionOptions> options, TimeProvider time, CancellationToken cancellationToken)
    {
        // 마지막 성공 run과, 지금쯤 성공했어야 하는 날짜의 run을 읽습니다.
        DateTime nowUtc = time.UtcNow;
        CollectionRun? lastSucceeded = await ledger.FindLastSucceededAsync(cancellationToken);
        IReadOnlyList<CollectionRun> expectedDateRuns = await ledger.ListOnOrRunningAsync(
            CollectionHealth.ExpectedSnapshotDate(nowUtc, options.Value), cancellationToken);

        // 판정하고 상태 코드와 함께 돌려줍니다.
        HealthEvaluation evaluation = CollectionHealth.Evaluate(nowUtc, options.Value, lastSucceeded, expectedDateRuns);
        var body = new HealthResponse(
            evaluation.IsHealthy ? "Healthy" : "Unhealthy",
            evaluation.Reason,
            evaluation.ExpectedSnapshotDate,
            lastSucceeded is null ? null : CollectionRunResponse.From(lastSucceeded));
        int statusCode = evaluation.IsHealthy ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable;
        return TypedResults.Json(body, statusCode: statusCode);
    }
}

/// <summary>
/// GET /health의 응답 본문입니다.
/// </summary>
/// <param name="Status">"Healthy" 또는 "Unhealthy".</param>
/// <param name="Reason">판정 근거.</param>
/// <param name="ExpectedSnapshotDate">지금쯤 성공했어야 하는 스냅숏 날짜(KST).</param>
/// <param name="LastSucceededRun">마지막으로 성공한 run. 없으면 null.</param>
public sealed record HealthResponse(
    string Status,
    string Reason,
    DateOnly ExpectedSnapshotDate,
    CollectionRunResponse? LastSucceededRun);
