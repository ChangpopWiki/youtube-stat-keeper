using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using YoutubeStatKeeper.Service.Data;
using YoutubeStatKeeper.Service.Models;
using YoutubeStatKeeper.Service.Pipeline;
using YoutubeStatKeeper.Service.Scheduling;

namespace YoutubeStatKeeper.Service.Endpoints;

/// <summary>
/// 수집 run 목록과 수집 상태 점검 API입니다.
/// </summary>
public static class RunEndpoints
{
    /// <summary>
    /// run 목록 요청에 limit가 없을 때 조회할 run 수입니다.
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
    public static void MapRunEndpoints(this WebApplication app)
    {
        app.MapGet("/collection-runs", GetRunsAsync)
            .WithTags(ApiDocs.CollectionTag)
            .WithTitle("수집 실행 기록")
            .WithLimit(DefaultRunLimit, MaxRunLimit);
        app.MapGet("/health", GetHealthAsync)
            .WithTags(ApiDocs.CollectionTag)
            .WithTitle("수집 상태 점검")
            .Produces<HealthResponse>()
            .Produces<HealthResponse>(StatusCodes.Status503ServiceUnavailable);
    }

    /// <summary>
    /// GET /collection-runs 요청을 처리하며, 최근 run을 시작 시각 내림차순으로 반환합니다.
    /// </summary>
    /// <remarks>
    /// 최근에 시작한 수집부터 나옵니다. 다른 응답의 runId는 여기의 id와 같습니다.
    /// </remarks>
    /// <param name="limit">조회할 run 수. 범위를 벗어나면 가장 가까운 값으로 맞춥니다.</param>
    /// <param name="runStore">run 기록을 읽을 run 저장소.</param>
    /// <param name="cancellationToken">요청 취소 토큰.</param>
    /// <returns>run 목록.</returns>
    internal static async Task<Ok<List<RunResponse>>> GetRunsAsync(
        int? limit, RunStore runStore, CancellationToken cancellationToken)
    {
        // 요청 수를 범위 안으로 맞춰 최근 run을 읽습니다.
        int count = Math.Clamp(limit ?? DefaultRunLimit, 1, MaxRunLimit);
        IReadOnlyList<Run> runs = await runStore.ListRecentAsync(count, cancellationToken);

        // 응답으로 바꿉니다.
        return TypedResults.Ok(runs.Select(RunResponse.From).ToList());
    }

    /// <summary>
    /// GET /health 요청을 처리하며, 수집이 스케줄을 따라오는지 판정 근거와 함께 반환합니다.
    /// </summary>
    /// <remarks>
    /// 수집이 예정대로 되고 있으면 200, 밀렸으면 503입니다.
    /// </remarks>
    /// <param name="runStore">run 기록을 읽을 run 저장소.</param>
    /// <param name="options">수집 설정.</param>
    /// <param name="time">현재 시각에 쓰는 시계.</param>
    /// <param name="cancellationToken">요청 취소 토큰.</param>
    /// <returns>정상이면 200, 아니면 503 응답.</returns>
    internal static async Task<JsonHttpResult<HealthResponse>> GetHealthAsync(
        RunStore runStore, IOptions<CollectionOptions> options, TimeProvider time, CancellationToken cancellationToken)
    {
        // 마지막 성공 run과, 지금쯤 채워졌어야 하는 예정분의 run을 읽습니다.
        DateTime nowUtc = time.UtcNow;
        Run? lastSucceeded = await runStore.FindLastSucceededAsync(cancellationToken);
        IReadOnlyList<Run> scheduledRuns = await runStore.ListStartedSinceOrRunningAsync(
            RunSchedule.LastScheduledUtc(nowUtc, options.Value), cancellationToken);

        // 판정하고 상태 코드와 함께 반환합니다.
        HealthEvaluation evaluation = RunHealth.Evaluate(nowUtc, options.Value, lastSucceeded, scheduledRuns);
        var body = new HealthResponse(
            evaluation.IsHealthy ? "Healthy" : "Unhealthy",
            evaluation.Reason,
            evaluation.ExpectedScheduledAt,
            lastSucceeded is null ? null : RunResponse.From(lastSucceeded));
        int statusCode = evaluation.IsHealthy ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable;
        return TypedResults.Json(body, statusCode: statusCode);
    }
}

/// <summary>
/// GET /health의 응답 본문입니다.
/// </summary>
/// <param name="Status">"Healthy" 또는 "Unhealthy".</param>
/// <param name="Reason">판정 근거.</param>
/// <param name="ExpectedScheduledAt">지금쯤 성공한 run이 그 뒤에 있어야 하는 예정 UTC 시각.</param>
/// <param name="LastSucceededRun">마지막으로 성공한 run. 없으면 null.</param>
public sealed record HealthResponse(
    string Status,
    string Reason,
    DateTime ExpectedScheduledAt,
    RunResponse? LastSucceededRun);
