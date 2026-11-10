using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using YoutubeStatKeeper.Core.Models;

namespace YoutubeStatKeeper.Tests.Endpoints;

/// <summary>
/// 실제 웹 호스트를 띄워 API의 응답 계약과 상태 코드를 검증하는 테스트입니다.
/// </summary>
public class ApiEndpointTests
{
    // 테스트 데이터
    private static readonly DateTime Published = new(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    private static readonly VideoMetadata MinimalMetadata = new("Title", "c1", "Ch", null, 0);

    /// <summary>
    /// GET 요청을 보내 상태 코드를 확인하고 응답 JSON을 돌려줍니다.
    /// </summary>
    /// <param name="client">테스트 호스트 클라이언트.</param>
    /// <param name="url">요청 URL.</param>
    /// <param name="expected">기대하는 상태 코드.</param>
    /// <returns>응답 JSON의 루트 요소.</returns>
    private static async Task<JsonElement> GetJsonAsync(
        HttpClient client, string url, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using HttpResponseMessage response = await client.GetAsync(url);
        await Assert.That(response.StatusCode).IsEqualTo(expected);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    /// <summary>
    /// 자동 실행 run을 만듭니다.
    /// </summary>
    /// <param name="snapshot">스냅숏 날짜(KST).</param>
    /// <param name="startedAt">시작한 UTC 시각.</param>
    /// <param name="status">run 상태.</param>
    /// <returns>run.</returns>
    private static CollectionRun NewRun(
        DateOnly snapshot, DateTime startedAt, CollectionRunStatus status = CollectionRunStatus.Succeeded) => new()
        {
            SnapshotDate = snapshot,
            Trigger = CollectionRunTrigger.Scheduled,
            Status = status,
            StartedAt = startedAt,
        };

    /// <summary>
    /// 영상 응답이 계약대로 필드를 내보내고 내부 필드는 숨기는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetVideo_ExistingVideo_ReturnsContractShape()
    {
        // Arrange
        // 태그·국가 코드가 있는 이용 불가 영상을 넣습니다.
        await using var factory = new ApiFactory();
        await factory.SeedAsync(dbContext =>
        {
            dbContext.Videos.Add(new Video
            {
                VideoId = "v1",
                Metadata = new VideoMetadata("Title", "c1", "Ch", Published, 3723, Tags: "a,b", RegionAllowed: "JP,KR"),
                Status = CollectionStatus.Unavailable,
                UpdatedAt = DateTime.UtcNow,
            });
            return Task.CompletedTask;
        });

        // Act
        // 영상을 요청합니다.
        JsonElement json = await GetJsonAsync(factory.CreateClient(), "/videos/v1");

        // Assert
        // 계약 필드는 있고, 시각은 UTC 표기이며, 내부 필드는 없어야 합니다.
        await Assert.That(json.GetProperty("videoId").GetString()).IsEqualTo("v1");
        await Assert.That(json.GetProperty("durationSeconds").GetInt32()).IsEqualTo(3723);
        await Assert.That(json.GetProperty("tags").EnumerateArray().Select(e => e.GetString()).ToArray())
            .IsEquivalentTo(new string?[] { "a", "b" });
        await Assert.That(json.GetProperty("regionAllowed").GetArrayLength()).IsEqualTo(2);
        await Assert.That(json.GetProperty("regionBlocked").ValueKind).IsEqualTo(JsonValueKind.Null);
        await Assert.That(json.GetProperty("status").GetString()).IsEqualTo("Unavailable");
        await Assert.That(json.GetProperty("publishedAt").GetString()?.EndsWith('Z')).IsTrue();
        await Assert.That(json.TryGetProperty("updatedAt", out _)).IsFalse();
        await Assert.That(json.TryGetProperty("video", out _)).IsFalse();
        await Assert.That(json.TryGetProperty("duration", out _)).IsFalse();
    }

    /// <summary>
    /// 태그가 없으면 빈 배열로 내보내는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetVideo_NullTags_ReturnsEmptyArray()
    {
        // Arrange
        // 태그가 없는 영상을 넣습니다.
        await using var factory = new ApiFactory();
        await factory.SeedAsync(dbContext =>
        {
            dbContext.Videos.Add(new Video { VideoId = "v1", Metadata = MinimalMetadata, UpdatedAt = DateTime.UtcNow });
            return Task.CompletedTask;
        });

        // Act
        // 영상을 요청합니다.
        JsonElement json = await GetJsonAsync(factory.CreateClient(), "/videos/v1");

        // Assert
        // tags가 빈 배열이어야 합니다.
        await Assert.That(json.GetProperty("tags").ValueKind).IsEqualTo(JsonValueKind.Array);
        await Assert.That(json.GetProperty("tags").GetArrayLength()).IsEqualTo(0);
    }

    /// <summary>
    /// 없는 영상이면 404를 돌려주는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetVideo_Missing_Returns404()
    {
        // Arrange
        // 빈 DB로 앱을 띄웁니다.
        await using var factory = new ApiFactory();

        // Act
        // 없는 영상을 요청합니다.
        using HttpResponseMessage response = await factory.CreateClient().GetAsync("/videos/nope");

        // Assert
        // 404여야 합니다.
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
    }

    /// <summary>
    /// 일일 통계를 날짜 오름차순으로 돌려주고 from/to로 좁히는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetVideoHistory_FromTo_FiltersAndOrdersAscending()
    {
        // Arrange
        // 날짜를 섞어 4일치 통계를 넣습니다.
        await using var factory = new ApiFactory();
        await factory.SeedAsync(dbContext =>
        {
            dbContext.CollectionRuns.Add(NewRun(new DateOnly(2026, 10, 1), Published));
            dbContext.Videos.Add(new Video { VideoId = "v1", Metadata = MinimalMetadata, UpdatedAt = DateTime.UtcNow });
            foreach (int day in new[] { 3, 1, 2, 4 })
                dbContext.VideoStatsDailies.Add(new VideoStatsDaily
                {
                    VideoId = "v1",
                    SnapshotDate = new DateOnly(2026, 10, day),
                    ViewCount = day * 10,
                    RunId = 1,
                });
            return Task.CompletedTask;
        });
        HttpClient client = factory.CreateClient();

        // Act
        // 전체와 범위를 각각 요청합니다.
        JsonElement all = await GetJsonAsync(client, "/videos/v1/history");
        JsonElement ranged = await GetJsonAsync(client, "/videos/v1/history?from=2026-10-02&to=2026-10-03");

        // Assert
        // 전체는 날짜순 4건, 범위는 이틀치여야 합니다.
        await Assert.That(all.GetArrayLength()).IsEqualTo(4);
        await Assert.That(all[0].GetProperty("snapshotDate").GetString()).IsEqualTo("2026-10-01");
        await Assert.That(all[0].GetProperty("runId").GetInt32()).IsEqualTo(1);
        await Assert.That(all[0].GetProperty("viewCount").GetInt64()).IsEqualTo(10L);
        await Assert.That(ranged.EnumerateArray().Select(e => e.GetProperty("snapshotDate").GetString()).ToArray())
            .IsEquivalentTo(new string?[] { "2026-10-02", "2026-10-03" });
    }

    /// <summary>
    /// 상태 이력이 계약 필드만 내보내는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetVideoStatusHistory_OneEntry_ReturnsContractFields()
    {
        // Arrange
        // 상태 이력 하나를 넣습니다.
        await using var factory = new ApiFactory();
        await factory.SeedAsync(dbContext =>
        {
            dbContext.CollectionRuns.Add(NewRun(new DateOnly(2026, 10, 1), Published));
            dbContext.Videos.Add(new Video { VideoId = "v1", Metadata = MinimalMetadata, UpdatedAt = DateTime.UtcNow });
            dbContext.VideoStatusHistories.Add(new VideoStatusHistory
            {
                VideoId = "v1",
                Status = CollectionStatus.Untracked,
                RecordedDate = new DateOnly(2026, 10, 1),
                RunId = 1,
            });
            return Task.CompletedTask;
        });

        // Act
        // 상태 이력을 요청합니다.
        JsonElement json = await GetJsonAsync(factory.CreateClient(), "/videos/v1/status-history");

        // Assert
        // 계약 필드는 있고 내부 ID·내비게이션은 없어야 합니다.
        await Assert.That(json.GetArrayLength()).IsEqualTo(1);
        JsonElement item = json[0];
        await Assert.That(item.GetProperty("recordedDate").GetString()).IsEqualTo("2026-10-01");
        await Assert.That(item.GetProperty("status").GetString()).IsEqualTo("Untracked");
        await Assert.That(item.GetProperty("runId").GetInt32()).IsEqualTo(1);
        await Assert.That(item.TryGetProperty("id", out _)).IsFalse();
        await Assert.That(item.TryGetProperty("video", out _)).IsFalse();
    }

    /// <summary>
    /// 채널 응답이 계약대로 나오고, 없는 채널이면 404인지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetChannel_ExistingAndMissing_ReturnsShapeAnd404()
    {
        // Arrange
        // 채널 하나를 넣습니다.
        await using var factory = new ApiFactory();
        await factory.SeedAsync(dbContext =>
        {
            dbContext.Channels.Add(new Channel
            {
                ChannelId = "c1",
                Metadata = new ChannelMetadata("Ch", null, null, Published),
                SubscriberCount = 5,
                Status = CollectionStatus.Available,
                UpdatedAt = DateTime.UtcNow,
            });
            return Task.CompletedTask;
        });
        HttpClient client = factory.CreateClient();

        // Act
        // 있는 채널과 없는 채널을 요청합니다.
        JsonElement json = await GetJsonAsync(client, "/channels/c1");
        using HttpResponseMessage missing = await client.GetAsync("/channels/nope");

        // Assert
        // 있는 채널은 계약 필드가 있고, 없는 채널은 404여야 합니다.
        await Assert.That(json.GetProperty("channelId").GetString()).IsEqualTo("c1");
        await Assert.That(json.GetProperty("subscriberCount").GetInt64()).IsEqualTo(5L);
        await Assert.That(json.GetProperty("status").GetString()).IsEqualTo("Available");
        await Assert.That(json.GetProperty("publishedAt").GetString()?.EndsWith('Z')).IsTrue();
        await Assert.That(json.TryGetProperty("updatedAt", out _)).IsFalse();
        await Assert.That(missing.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
    }

    /// <summary>
    /// run 목록이 최신순 기본 30건이고, limit를 1에서 365 사이로 맞추는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetCollectionRuns_VariousLimits_NewestFirstDefault30AndClamped()
    {
        // Arrange
        // 하루 간격으로 run 40개를 넣습니다.
        await using var factory = new ApiFactory();
        var baseTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await factory.SeedAsync(dbContext =>
        {
            for (int i = 0; i < 40; i++)
                dbContext.CollectionRuns.Add(NewRun(new DateOnly(2026, 1, 1).AddDays(i), baseTime.AddDays(i)));
            return Task.CompletedTask;
        });
        HttpClient client = factory.CreateClient();

        // Act
        // 기본 limit로 요청합니다.
        JsonElement defaultPage = await GetJsonAsync(client, "/collection-runs");

        // Assert
        // 최신 30건이 계약 형식으로 오고, 범위 밖 limit는 맞춰져야 합니다.
        await Assert.That(defaultPage.GetArrayLength()).IsEqualTo(30);
        await Assert.That(defaultPage[0].GetProperty("id").GetInt32()).IsEqualTo(40);
        await Assert.That(defaultPage[0].GetProperty("startedAt").GetString()?.EndsWith('Z')).IsTrue();
        await Assert.That(defaultPage[0].GetProperty("status").GetString()).IsEqualTo("Succeeded");
        await Assert.That(defaultPage[0].GetProperty("trigger").GetString()).IsEqualTo("Scheduled");
        await Assert.That(defaultPage[29].GetProperty("id").GetInt32()).IsEqualTo(11);
        await Assert.That((await GetJsonAsync(client, "/collection-runs?limit=0")).GetArrayLength()).IsEqualTo(1);
        await Assert.That((await GetJsonAsync(client, "/collection-runs?limit=-5")).GetArrayLength()).IsEqualTo(1);
        await Assert.That((await GetJsonAsync(client, "/collection-runs?limit=5")).GetArrayLength()).IsEqualTo(5);
        await Assert.That((await GetJsonAsync(client, "/collection-runs?limit=100000")).GetArrayLength()).IsEqualTo(40);
    }

    /// <summary>
    /// run이 없으면 상태 점검이 503인지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetHealth_NoRuns_Returns503()
    {
        // Arrange
        // 빈 DB로 앱을 띄웁니다.
        await using var factory = new ApiFactory();

        // Act
        // 상태 점검을 요청합니다(503을 기대).
        JsonElement json = await GetJsonAsync(factory.CreateClient(), "/health", HttpStatusCode.ServiceUnavailable);

        // Assert
        // 비정상이고 마지막 성공 run이 없어야 합니다.
        await Assert.That(json.GetProperty("status").GetString()).IsEqualTo("Unhealthy");
        await Assert.That(json.GetProperty("lastSucceededRun").ValueKind).IsEqualTo(JsonValueKind.Null);
    }

    /// <summary>
    /// 오늘(KST) 성공 run이 있으면 상태 점검이 200인지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetHealth_SucceededRunForTodayKst_Returns200()
    {
        // Arrange
        // 오늘 날짜의 성공 run을 넣습니다.
        await using var factory = new ApiFactory(timeKst: "00:00");
        var todayKst = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(9));
        await factory.SeedAsync(dbContext =>
        {
            dbContext.CollectionRuns.Add(NewRun(todayKst, DateTime.UtcNow));
            return Task.CompletedTask;
        });

        // Act
        // 상태 점검을 요청합니다.
        JsonElement json = await GetJsonAsync(factory.CreateClient(), "/health");

        // Assert
        // 정상이고 기대 날짜와 마지막 성공 run이 오늘이어야 합니다.
        await Assert.That(json.GetProperty("status").GetString()).IsEqualTo("Healthy");
        await Assert.That(json.GetProperty("expectedSnapshotDate").GetString()).IsEqualTo(todayKst.ToString("yyyy-MM-dd"));
        await Assert.That(json.GetProperty("lastSucceededRun").GetProperty("snapshotDate").GetString())
            .IsEqualTo(todayKst.ToString("yyyy-MM-dd"));
    }

    /// <summary>
    /// 오늘 실패한 run만 있으면 상태 점검이 503인지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetHealth_OnlyFailedRunToday_Returns503()
    {
        // Arrange
        // 오늘 날짜의 실패 run을 넣습니다.
        await using var factory = new ApiFactory(timeKst: "00:00");
        var todayKst = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(9));
        await factory.SeedAsync(dbContext =>
        {
            dbContext.CollectionRuns.Add(NewRun(todayKst, DateTime.UtcNow, CollectionRunStatus.Failed));
            return Task.CompletedTask;
        });

        // Act & Assert
        // 503이어야 합니다.
        await GetJsonAsync(factory.CreateClient(), "/health", HttpStatusCode.ServiceUnavailable);
    }

    /// <summary>
    /// API 키가 없으면 기동 시 설정 검증이 실패하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Startup_MissingApiKey_ThrowsOptionsValidationException()
    {
        // Arrange
        // API 키 없이 팩터리를 만듭니다.
        await using var factory = new ApiFactory(apiKey: null);

        // Act
        // 호스트를 띄웁니다.
        OptionsValidationException? exception = await Assert.That(() => { factory.CreateClient(); return Task.CompletedTask; })
            .Throws<OptionsValidationException>();

        // Assert
        // 메시지가 빠진 설정을 가리켜야 합니다.
        await Assert.That(exception?.Message).Contains("YouTube:ApiKey");
    }
}
