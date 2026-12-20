using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using YoutubeStatKeeper.Service;
using YoutubeStatKeeper.Service.Models;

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
    /// <param name="startedAt">시작한 UTC 시각.</param>
    /// <param name="status">run 상태.</param>
    /// <returns>run.</returns>
    private static Run NewRun(DateTime startedAt, RunStatus status = RunStatus.Succeeded) => new()
    {
        Trigger = RunTrigger.Scheduled,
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
                Status = TrackingStatus.Unavailable,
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
    /// 통계를 run마다 수집 시각 오름차순으로 돌려주고, from/to를 run 시작 시각의 KST 날짜로 좁히는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetVideoHistory_FromTo_FiltersByKstStartAndOrdersAscending()
    {
        // Arrange
        // KST 10월 2일에 두 번, 그 앞뒤 날짜에 한 번씩 수집한 통계를 순서를 섞어 넣습니다.
        // 10월 2일 23:30과 10월 3일 00:30(KST)은 UTC로는 같은 날이라 날짜 경계를 KST로 가르는지도 봅니다.
        DateTime[] startedAtKst =
        [
            new(2026, 10, 1, 9, 0, 0),
            new(2026, 10, 2, 9, 0, 0),
            new(2026, 10, 2, 23, 30, 0),
            new(2026, 10, 3, 0, 30, 0),
            new(2026, 10, 4, 9, 0, 0),
        ];
        await using var factory = new ApiFactory();
        await factory.SeedAsync(dbContext =>
        {
            foreach (DateTime kst in startedAtKst)
                dbContext.Runs.Add(NewRun(KstDate.KstToUtc(kst)));
            dbContext.Videos.Add(new Video { VideoId = "v1", Metadata = MinimalMetadata, UpdatedAt = DateTime.UtcNow });
            foreach (int runId in new[] { 3, 1, 5, 2, 4 })
                dbContext.VideoStatsHistories.Add(
                    new VideoStatsHistory { VideoId = "v1", RunId = runId, ViewCount = runId * 10 });
            return Task.CompletedTask;
        });
        HttpClient client = factory.CreateClient();

        // Act
        // 전체와 범위를 각각 요청합니다.
        JsonElement all = await GetJsonAsync(client, "/videos/v1/history");
        JsonElement ranged = await GetJsonAsync(client, "/videos/v1/history?from=2026-10-02&to=2026-10-03");

        // Assert
        // 전체는 수집 시각순 5건이고, 범위는 KST 10월 2일의 두 건과 3일의 한 건이어야 합니다.
        await Assert.That(string.Join(",", all.EnumerateArray().Select(e => e.GetProperty("runId").GetInt32())))
            .IsEqualTo("1,2,3,4,5");
        await Assert.That(all[0].GetProperty("collectedAt").GetString()).IsEqualTo("2026-10-01T00:00:00Z");
        await Assert.That(all[0].GetProperty("viewCount").GetInt64()).IsEqualTo(10L);
        await Assert.That(string.Join(",", ranged.EnumerateArray().Select(e => e.GetProperty("runId").GetInt32())))
            .IsEqualTo("2,3,4");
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
            dbContext.Runs.Add(NewRun(Published));
            dbContext.Videos.Add(new Video { VideoId = "v1", Metadata = MinimalMetadata, UpdatedAt = DateTime.UtcNow });
            dbContext.VideoStatusHistories.Add(new VideoStatusHistory
            {
                VideoId = "v1",
                Status = TrackingStatus.Untracked,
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
                Status = TrackingStatus.Available,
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
    public async Task GetRuns_VariousLimits_NewestFirstDefault30AndClamped()
    {
        // Arrange
        // 하루 간격으로 run 40개를 넣습니다.
        await using var factory = new ApiFactory();
        var baseTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await factory.SeedAsync(dbContext =>
        {
            for (int i = 0; i < 40; i++)
                dbContext.Runs.Add(NewRun(baseTime.AddDays(i)));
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
    /// 가장 최근 예정 시각 뒤에 성공 run이 있으면 상태 점검이 200인지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetHealth_SucceededRunAfterLastSchedule_Returns200()
    {
        // Arrange
        // 매일 KST 자정이 예정 시각일 때, 방금 시작한 성공 run을 넣습니다.
        await using var factory = new ApiFactory(timeKst: "00:00");
        DateTime startedAt = DateTime.UtcNow;
        await factory.SeedAsync(dbContext =>
        {
            dbContext.Runs.Add(NewRun(startedAt));
            return Task.CompletedTask;
        });

        // Act
        // 상태 점검을 요청합니다.
        JsonElement json = await GetJsonAsync(factory.CreateClient(), "/health");

        // Assert
        // 정상이고, 기대 예정 시각은 오늘 KST 자정, 마지막 성공 run은 넣은 run이어야 합니다.
        await Assert.That(json.GetProperty("status").GetString()).IsEqualTo("Healthy");
        await Assert.That(json.GetProperty("expectedScheduledAt").GetDateTime())
            .IsEqualTo(KstDate.StartUtcOf(KstDate.DateOf(startedAt)));
        await Assert.That(json.GetProperty("lastSucceededRun").GetProperty("startedAt").GetDateTime()).IsEqualTo(startedAt);
    }

    /// <summary>
    /// 가장 최근 예정 시각 뒤에 실패한 run만 있으면 상태 점검이 503인지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetHealth_OnlyFailedRunAfterLastSchedule_Returns503()
    {
        // Arrange
        // 방금 실패한 run을 넣습니다.
        await using var factory = new ApiFactory(timeKst: "00:00");
        await factory.SeedAsync(dbContext =>
        {
            dbContext.Runs.Add(NewRun(DateTime.UtcNow, RunStatus.Failed));
            return Task.CompletedTask;
        });

        // Act & Assert
        // 503이어야 합니다.
        await GetJsonAsync(factory.CreateClient(), "/health", HttpStatusCode.ServiceUnavailable);
    }

    /// <summary>
    /// 두 run 사이의 변경 기록이 메타데이터와 상태 변경을 대상별 시간순으로 계약대로 내보내는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetChanges_Range_ReturnsEntriesPerTarget()
    {
        // Arrange
        // run 1에 영상 v1을 기록하고, run 2에서 제목을 바꾸고, run 3에서 이용 불가가 됩니다.
        await using var factory = new ApiFactory();
        var firstVideo = new VideoMetadata("Old", "c1", "Ch", Published, 60);
        await factory.SeedAsync(dbContext =>
        {
            foreach (int day in new[] { 1, 2, 3 })
                dbContext.Runs.Add(NewRun(KstDate.StartUtcOf(new DateOnly(2026, 10, day))));
            dbContext.Videos.Add(new Video
            {
                VideoId = "v1",
                Metadata = firstVideo with { Title = "New" },
                Status = TrackingStatus.Unavailable,
                UpdatedAt = DateTime.UtcNow,
            });
            dbContext.VideoMetadataHistories.AddRange(
                new VideoMetadataHistory
                {
                    VideoId = "v1",
                    Metadata = firstVideo,
                    RecordedDate = new DateOnly(2026, 10, 1),
                    RunId = 1,
                },
                new VideoMetadataHistory
                {
                    VideoId = "v1",
                    Metadata = firstVideo with { Title = "New" },
                    RecordedDate = new DateOnly(2026, 10, 2),
                    RunId = 2,
                });
            dbContext.VideoStatusHistories.AddRange(
                new VideoStatusHistory
                {
                    VideoId = "v1",
                    Status = TrackingStatus.Available,
                    RecordedDate = new DateOnly(2026, 10, 1),
                    RunId = 1,
                },
                new VideoStatusHistory
                {
                    VideoId = "v1",
                    Status = TrackingStatus.Unavailable,
                    RecordedDate = new DateOnly(2026, 10, 3),
                    RunId = 3,
                });
            return Task.CompletedTask;
        });

        // Act
        // run 1 이후의 변경을 끝 run 없이 요청합니다.
        JsonElement json = await GetJsonAsync(factory.CreateClient(), "/changes?from=1");

        // Assert
        // 끝 run은 마지막 run이고, v1은 run 1 시점의 시작 상태 뒤로 제목 변경과 상태 변경이 run별로 담겨야 합니다.
        await Assert.That(json.GetProperty("fromRunId").GetInt32()).IsEqualTo(1);
        await Assert.That(json.GetProperty("toRunId").GetInt32()).IsEqualTo(3);
        await Assert.That(json.GetProperty("channels").GetArrayLength()).IsEqualTo(0);
        JsonElement v1 = json.GetProperty("videos").EnumerateArray().Single();
        await Assert.That(v1.GetProperty("id").GetString()).IsEqualTo("v1");
        await Assert.That(v1.GetProperty("title").GetString()).IsEqualTo("New");
        await Assert.That(v1.GetProperty("isNew").GetBoolean()).IsFalse();
        JsonElement timeline = v1.GetProperty("timeline");
        await Assert.That(timeline.GetArrayLength()).IsEqualTo(3);
        await Assert.That(timeline[0].GetProperty("runId").GetInt32()).IsEqualTo(1);
        await Assert.That(timeline[0].GetProperty("recordedDate").GetString()).IsEqualTo("2026-10-01");
        await Assert.That(timeline[0].GetProperty("values").GetProperty("title").GetString()).IsEqualTo("Old");
        await Assert.That(timeline[0].GetProperty("values").GetProperty("status").GetString()).IsEqualTo("Available");
        await Assert.That(timeline[1].GetProperty("runId").GetInt32()).IsEqualTo(2);
        await Assert.That(timeline[1].GetProperty("values").GetProperty("title").GetString()).IsEqualTo("New");
        await Assert.That(timeline[2].GetProperty("runId").GetInt32()).IsEqualTo(3);
        await Assert.That(timeline[2].GetProperty("values").GetProperty("status").GetString()).IsEqualTo("Unavailable");
    }

    /// <summary>
    /// 범위가 뒤집혔거나, from이 없거나, 없는 run이면 400을 돌려주는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetChanges_InvalidRange_Returns400()
    {
        // Arrange
        // 빈 DB로 앱을 띄웁니다.
        await using var factory = new ApiFactory();
        HttpClient client = factory.CreateClient();

        // Act
        // 뒤집힌 범위, 음수 시작, 시작 없음, 없는 시작 run을 요청합니다.
        using HttpResponseMessage reversed = await client.GetAsync("/changes?from=5&to=3");
        using HttpResponseMessage negative = await client.GetAsync("/changes?from=-1&to=3");
        using HttpResponseMessage missing = await client.GetAsync("/changes");
        using HttpResponseMessage unknownRun = await client.GetAsync("/changes?from=5&to=9");

        // Assert
        // 모두 400이어야 합니다.
        await Assert.That(reversed.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
        await Assert.That(negative.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
        await Assert.That(missing.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
        await Assert.That(unknownRun.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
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

    /// <summary>
    /// 뜻이 바뀐 옛 키 Collection:MaxRunsPerDay가 남아 있으면 기동 시 설정 검증이 실패하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Startup_OldMaxRunsPerDayKey_ThrowsOptionsValidationException()
    {
        // Arrange
        // 옛 키를 넣은 팩터리를 만듭니다.
        await using var factory = new ApiFactory(settings: new Dictionary<string, string>
        {
            ["Collection:MaxRunsPerDay"] = "4",
        });

        // Act
        // 호스트를 띄웁니다.
        OptionsValidationException? exception = await Assert.That(() => { factory.CreateClient(); return Task.CompletedTask; })
            .Throws<OptionsValidationException>();

        // Assert
        // 메시지가 새 키를 가리켜야 합니다.
        await Assert.That(exception?.Message).Contains("Collection:MaxRunsPerSchedule");
    }
}
