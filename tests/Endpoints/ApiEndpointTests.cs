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
    /// GET 요청을 보내 상태 코드를 확인하고 응답 JSON을 반환합니다.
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
    /// 목록 조회에 쓸 영상을 만듭니다.
    /// </summary>
    /// <param name="videoId">영상 ID.</param>
    /// <param name="viewCount">조회수.</param>
    /// <param name="channelId">채널 ID.</param>
    /// <param name="status">추적 상태.</param>
    /// <returns>영상.</returns>
    private static Video NewVideo(
        string videoId,
        long? viewCount = null,
        string channelId = "c1",
        TrackingStatus status = TrackingStatus.Available) => new()
        {
            VideoId = videoId,
            Metadata = MinimalMetadata with { ChannelId = channelId },
            ViewCount = viewCount,
            Status = status,
            UpdatedAt = DateTime.UtcNow,
        };

    /// <summary>
    /// 목록 조회에 쓸 채널을 만듭니다.
    /// </summary>
    /// <param name="channelId">채널 ID.</param>
    /// <param name="viewCount">채널 전체 조회수.</param>
    /// <param name="subscriberCount">구독자 수.</param>
    /// <param name="videoCount">채널에 올라온 영상 수.</param>
    /// <param name="status">추적 상태.</param>
    /// <returns>채널.</returns>
    private static Channel NewChannel(
        string channelId,
        long? viewCount = null,
        long? subscriberCount = null,
        long? videoCount = null,
        TrackingStatus status = TrackingStatus.Available) => new()
        {
            ChannelId = channelId,
            Metadata = new ChannelMetadata("Ch", null, null, null),
            ViewCount = viewCount,
            SubscriberCount = subscriberCount,
            VideoCount = videoCount,
            Status = status,
            UpdatedAt = DateTime.UtcNow,
        };

    /// <summary>
    /// 영상 목록 응답에서 영상 ID를 순서대로 콤마로 이어 반환합니다.
    /// </summary>
    /// <param name="list">영상 목록 응답.</param>
    /// <returns>콤마로 이은 영상 ID.</returns>
    private static string VideoIdsOf(JsonElement list) =>
        string.Join(",", list.GetProperty("items").EnumerateArray().Select(e => e.GetProperty("videoId").GetString()));

    /// <summary>
    /// 영상 응답이 계약대로 필드를 내보내고 내부 필드는 숨기는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetVideo_ExistingVideo_ReturnsContractShape()
    {
        // Arrange
        // 태그·국가 코드·썸네일이 있는 이용 불가 영상을 넣습니다.
        await using var factory = new ApiFactory();
        await factory.SeedAsync(dbContext =>
        {
            dbContext.Videos.Add(new Video
            {
                VideoId = "v1",
                Metadata = new VideoMetadata("Title", "c1", "Ch", Published, 3723, Tags: "a,b", RegionAllowed: "JP,KR"),
                ThumbnailUrl = "https://i.ytimg.com/vi/v1/maxresdefault.jpg",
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
        await Assert.That(json.GetProperty("thumbnailUrl").GetString())
            .IsEqualTo("https://i.ytimg.com/vi/v1/maxresdefault.jpg");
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
    /// 없는 영상이면 404를 반환하는지 확인합니다.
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
    /// 영상 목록이 마지막 성공 run과 요약 필드만 내보내는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetVideos_NoParameters_ReturnsSummaryAndLastSucceededRun()
    {
        // Arrange
        // 성공한 run 뒤에 실패한 run을 넣고, 설명과 태그가 있는 영상을 넣습니다.
        await using var factory = new ApiFactory();
        await factory.SeedAsync(dbContext =>
        {
            dbContext.Runs.Add(NewRun(Published));
            dbContext.Runs.Add(NewRun(Published.AddDays(1), RunStatus.Failed));
            dbContext.Videos.Add(new Video
            {
                VideoId = "v1",
                Metadata = new VideoMetadata(
                    "Title", "c1", "Ch", Published, 141, Tags: "a,b", Description: "Desc", PrivacyStatus: "unlisted"),
                ViewCount = 30,
                LikeCount = 20,
                CommentCount = 10,
                UpdatedAt = DateTime.UtcNow,
            });
            return Task.CompletedTask;
        });

        // Act
        // 조건 없이 목록을 요청합니다.
        JsonElement json = await GetJsonAsync(factory.CreateClient(), "/videos");

        // Assert
        // 마지막 성공 run과 요약 필드가 있고, 설명·태그와 내부 필드는 없어야 합니다.
        await Assert.That(json.GetProperty("runId").GetInt32()).IsEqualTo(1);
        await Assert.That(json.GetProperty("collectedAt").GetString()).IsEqualTo("2024-01-02T03:04:05Z");
        await Assert.That(json.GetProperty("total").GetInt32()).IsEqualTo(1);
        await Assert.That(json.GetProperty("missing").GetArrayLength()).IsEqualTo(0);
        JsonElement item = json.GetProperty("items")[0];
        await Assert.That(string.Join(",", item.EnumerateObject().Select(p => p.Name))).IsEqualTo(
            "videoId,title,channelId,channelTitle,publishedAt,durationSeconds,privacyStatus,viewCount,likeCount,commentCount,status,statusSince");
        await Assert.That(item.GetProperty("publishedAt").GetString()).IsEqualTo("2024-01-02T03:04:05Z");
        await Assert.That(item.GetProperty("durationSeconds").GetInt32()).IsEqualTo(141);
        await Assert.That(item.GetProperty("privacyStatus").GetString()).IsEqualTo("unlisted");
        await Assert.That(item.GetProperty("viewCount").GetInt64()).IsEqualTo(30L);
        await Assert.That(item.GetProperty("likeCount").GetInt64()).IsEqualTo(20L);
        await Assert.That(item.GetProperty("commentCount").GetInt64()).IsEqualTo(10L);
        await Assert.That(item.GetProperty("status").GetString()).IsEqualTo("Available");
    }

    /// <summary>
    /// 수집한 적이 없으면 run 정보가 null이고 목록이 비는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetVideos_EmptyDatabase_ReturnsNullRunAndNoItems()
    {
        // Arrange
        // 빈 DB로 앱을 띄웁니다.
        await using var factory = new ApiFactory();

        // Act
        // 목록을 요청합니다.
        JsonElement json = await GetJsonAsync(factory.CreateClient(), "/videos");

        // Assert
        // run 정보는 null, 목록은 비어 있어야 합니다.
        await Assert.That(json.GetProperty("runId").ValueKind).IsEqualTo(JsonValueKind.Null);
        await Assert.That(json.GetProperty("collectedAt").ValueKind).IsEqualTo(JsonValueKind.Null);
        await Assert.That(json.GetProperty("total").GetInt32()).IsEqualTo(0);
        await Assert.That(json.GetProperty("items").GetArrayLength()).IsEqualTo(0);
    }

    /// <summary>
    /// 정렬 기준과 방향을 따르고, 값이 같으면 영상 ID순으로, 값이 없으면 맨 뒤에 놓는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetVideos_Sort_OrdersByKeyThenIdWithMissingLast()
    {
        // Arrange
        // 기준마다 순서가 다르고, 같은 값(b, a)과 빈 값(n)이 섞인 영상을 넣습니다.
        await using var factory = new ApiFactory();
        await factory.SeedAsync(dbContext =>
        {
            void Add(string videoId, long? views, long? likes, long? comments, int? publishedDay) =>
                dbContext.Videos.Add(new Video
                {
                    VideoId = videoId,
                    Metadata = MinimalMetadata with
                    {
                        PublishedAt = publishedDay is { } day ? Published.AddDays(day) : null,
                    },
                    ViewCount = views,
                    LikeCount = likes,
                    CommentCount = comments,
                    UpdatedAt = DateTime.UtcNow,
                });
            Add("n", null, null, null, null);
            Add("b", 20, 5, 1, 3);
            Add("a", 20, 5, 1, 3);
            Add("c", 30, 1, 9, 2);
            Add("d", 10, 9, 5, 4);
            return Task.CompletedTask;
        });
        HttpClient client = factory.CreateClient();

        // Act
        // 정렬 기준과 방향마다 요청합니다.
        var orders = new Dictionary<string, string>();
        foreach (string query in new[]
        {
            "", "?sort=-viewCount", "?sort=viewCount", "?sort=-likeCount", "?sort=likeCount",
            "?sort=-commentCount", "?sort=commentCount", "?sort=-publishedAt", "?sort=publishedAt",
        })
            orders[query] = VideoIdsOf(await GetJsonAsync(client, $"/videos{query}"));

        // Assert
        // 기본은 조회수 내림차순이고, 방향과 관계없이 a가 b보다 앞서며 n이 맨 뒤여야 합니다.
        await Assert.That(orders[""]).IsEqualTo("c,a,b,d,n");
        await Assert.That(orders["?sort=-viewCount"]).IsEqualTo("c,a,b,d,n");
        await Assert.That(orders["?sort=viewCount"]).IsEqualTo("d,a,b,c,n");
        await Assert.That(orders["?sort=-likeCount"]).IsEqualTo("d,a,b,c,n");
        await Assert.That(orders["?sort=likeCount"]).IsEqualTo("c,a,b,d,n");
        await Assert.That(orders["?sort=-commentCount"]).IsEqualTo("c,d,a,b,n");
        await Assert.That(orders["?sort=commentCount"]).IsEqualTo("a,b,d,c,n");
        await Assert.That(orders["?sort=-publishedAt"]).IsEqualTo("d,a,b,c,n");
        await Assert.That(orders["?sort=publishedAt"]).IsEqualTo("c,a,b,d,n");
    }

    /// <summary>
    /// statusSince가 지금 추적 상태를 처음 기록한 run의 시각이고, 그 시각으로 정렬되는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetVideos_StatusSince_UsesLatestStatusChange()
    {
        // Arrange
        // 하루 간격의 run 넷과, 상태가 바뀐 적 없는 영상, 한 번 바뀐 영상, 같은 날 돌아온 영상, 이력이 없는 영상을 넣습니다.
        await using var factory = new ApiFactory();
        await factory.SeedAsync(dbContext =>
        {
            for (int i = 0; i < 4; i++)
                dbContext.Runs.Add(NewRun(Published.AddDays(i)));

            void Add(string videoId, params (int RunId, int Day, TrackingStatus Status)[] changes)
            {
                dbContext.Videos.Add(NewVideo(
                    videoId, status: changes.Length == 0 ? TrackingStatus.Available : changes[^1].Status));
                foreach ((int runId, int day, TrackingStatus status) in changes)
                    dbContext.VideoStatusHistories.Add(new VideoStatusHistory
                    {
                        VideoId = videoId,
                        Status = status,
                        RecordedDate = new DateOnly(2024, 1, day),
                        RunId = runId,
                    });
            }

            Add("steady", (1, 2, TrackingStatus.Available));
            Add("gone", (1, 2, TrackingStatus.Available), (2, 3, TrackingStatus.Unavailable));
            Add("later", (1, 2, TrackingStatus.Available), (4, 5, TrackingStatus.Unavailable));
            Add("back", (1, 2, TrackingStatus.Available), (2, 3, TrackingStatus.Unavailable), (3, 3, TrackingStatus.Available));
            Add("none");
            return Task.CompletedTask;
        });
        HttpClient client = factory.CreateClient();

        // Act
        // 방향을 바꿔 정렬하고, 지금 조회되지 않는 영상만 거르고, ids와 영상 하나로도 요청합니다.
        JsonElement latest = await GetJsonAsync(client, "/videos?sort=-statusSince");
        JsonElement earliest = await GetJsonAsync(client, "/videos?sort=statusSince");
        JsonElement unavailable = await GetJsonAsync(client, "/videos?status=Unavailable&sort=-statusSince");
        JsonElement byId = await GetJsonAsync(client, "/videos?ids=back");
        JsonElement single = await GetJsonAsync(client, "/videos/gone");
        JsonElement noHistory = await GetJsonAsync(client, "/videos/none");

        // Assert
        // 마지막으로 상태가 바뀐 run의 시각이어야 하고, 이력이 없으면 null이며 정렬에서 맨 뒤여야 합니다.
        await Assert.That(VideoIdsOf(latest)).IsEqualTo("later,back,gone,steady,none");
        await Assert.That(VideoIdsOf(earliest)).IsEqualTo("steady,gone,back,later,none");
        await Assert.That(VideoIdsOf(unavailable)).IsEqualTo("later,gone");
        await Assert.That(latest.GetProperty("items")[0].GetProperty("statusSince").GetString()).IsEqualTo("2024-01-05T03:04:05Z");
        await Assert.That(byId.GetProperty("items")[0].GetProperty("statusSince").GetString()).IsEqualTo("2024-01-04T03:04:05Z");
        await Assert.That(single.GetProperty("statusSince").GetString()).IsEqualTo("2024-01-03T03:04:05Z");
        await Assert.That(noHistory.GetProperty("statusSince").ValueKind).IsEqualTo(JsonValueKind.Null);
    }

    /// <summary>
    /// limit와 offset으로 페이지를 나누고, 범위를 벗어난 값은 범위 안으로 맞추는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetVideos_Paging_SlicesAndClamps()
    {
        // Arrange
        // 조회수가 모두 다른 영상을 상한보다 많이 넣습니다.
        await using var factory = new ApiFactory();
        await factory.SeedAsync(dbContext =>
        {
            for (int i = 0; i < 120; i++)
                dbContext.Videos.Add(NewVideo($"v{i:000}", viewCount: 1000 - i));
            return Task.CompletedTask;
        });
        HttpClient client = factory.CreateClient();

        // Act
        // 기본값, 중간 페이지, 끝을 넘은 페이지, 범위를 벗어난 값을 각각 요청합니다.
        JsonElement defaults = await GetJsonAsync(client, "/videos");
        JsonElement middle = await GetJsonAsync(client, "/videos?limit=2&offset=3");
        JsonElement beyond = await GetJsonAsync(client, "/videos?offset=500");
        JsonElement tooMany = await GetJsonAsync(client, "/videos?limit=1000");
        JsonElement tooSmall = await GetJsonAsync(client, "/videos?limit=0&offset=-5");

        // Assert
        // 페이지와 관계없이 total은 전체 수이고, limit는 1~100, offset은 0 이상으로 맞춰져야 합니다.
        await Assert.That(defaults.GetProperty("items").GetArrayLength()).IsEqualTo(50);
        await Assert.That(VideoIdsOf(middle)).IsEqualTo("v003,v004");
        await Assert.That(middle.GetProperty("total").GetInt32()).IsEqualTo(120);
        await Assert.That(beyond.GetProperty("items").GetArrayLength()).IsEqualTo(0);
        await Assert.That(beyond.GetProperty("total").GetInt32()).IsEqualTo(120);
        await Assert.That(tooMany.GetProperty("items").GetArrayLength()).IsEqualTo(100);
        await Assert.That(VideoIdsOf(tooSmall)).IsEqualTo("v000");
    }

    /// <summary>
    /// 채널과 추적 상태로 거르고, 없는 채널이면 빈 목록을 반환하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetVideos_ChannelAndStatus_FiltersItemsAndTotal()
    {
        // Arrange
        // 채널과 상태가 다른 영상을 넣습니다.
        await using var factory = new ApiFactory();
        await factory.SeedAsync(dbContext =>
        {
            dbContext.Videos.Add(NewVideo("a", 40, "c1"));
            dbContext.Videos.Add(NewVideo("b", 30, "c1", TrackingStatus.Unavailable));
            dbContext.Videos.Add(NewVideo("c", 20, "c2"));
            dbContext.Videos.Add(NewVideo("d", 10, "c2", TrackingStatus.Untracked));
            return Task.CompletedTask;
        });
        HttpClient client = factory.CreateClient();

        // Act
        // 조건 없음, 채널, 상태, 둘 다, 없는 채널을 각각 요청합니다.
        JsonElement all = await GetJsonAsync(client, "/videos");
        JsonElement channel = await GetJsonAsync(client, "/videos?channelId=c1&limit=1");
        JsonElement status = await GetJsonAsync(client, "/videos?status=Available");
        JsonElement both = await GetJsonAsync(client, "/videos?channelId=c2&status=Untracked");
        JsonElement unknownChannel = await GetJsonAsync(client, "/videos?channelId=nope");

        // Assert
        // 조건에 맞는 영상만 남고, total은 거른 뒤의 수여야 합니다.
        await Assert.That(VideoIdsOf(all)).IsEqualTo("a,b,c,d");
        await Assert.That(VideoIdsOf(channel)).IsEqualTo("a");
        await Assert.That(channel.GetProperty("total").GetInt32()).IsEqualTo(2);
        await Assert.That(VideoIdsOf(status)).IsEqualTo("a,c");
        await Assert.That(VideoIdsOf(both)).IsEqualTo("d");
        await Assert.That(unknownChannel.GetProperty("total").GetInt32()).IsEqualTo(0);
        await Assert.That(unknownChannel.GetProperty("items").GetArrayLength()).IsEqualTo(0);
    }

    /// <summary>
    /// ids로 요청하면 중복 없이 요청한 순서대로 반환하고, 기록이 없거나 형식이 틀린 ID를 missing에 담는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetVideos_Ids_ReturnsRequestedOrderAndMissing()
    {
        // Arrange
        // 대소문자만 다른 ID까지 넣어 ID를 그대로 비교하는지도 봅니다.
        await using var factory = new ApiFactory();
        await factory.SeedAsync(dbContext =>
        {
            dbContext.Videos.Add(NewVideo("aaaaaaaaaaa", 10));
            dbContext.Videos.Add(NewVideo("AAAAAAAAAAA", 20));
            dbContext.Videos.Add(NewVideo("bbbbbbbbbbb", 30, status: TrackingStatus.Untracked));
            return Task.CompletedTask;
        });
        HttpClient client = factory.CreateClient();

        // Act
        // 순서를 섞어 중복, 기록 없는 ID, 틀린 형식을 함께 요청하고, 빈 ids도 요청합니다.
        JsonElement json = await GetJsonAsync(
            client, "/videos?ids=aaaaaaaaaaa,ccccccccccc,%20bbbbbbbbbbb,bad!,aaaaaaaaaaa,,AAAAAAAAAAA");
        JsonElement empty = await GetJsonAsync(client, "/videos?ids=");

        // Assert
        // 요청 순서를 지키고 없는 ID를 알려야 하며, 빈 ids는 전체 목록이 아니라 빈 목록이어야 합니다.
        await Assert.That(VideoIdsOf(json)).IsEqualTo("aaaaaaaaaaa,bbbbbbbbbbb,AAAAAAAAAAA");
        await Assert.That(json.GetProperty("total").GetInt32()).IsEqualTo(3);
        await Assert.That(string.Join(",", json.GetProperty("missing").EnumerateArray().Select(e => e.GetString())))
            .IsEqualTo("ccccccccccc,bad!");
        await Assert.That(empty.GetProperty("total").GetInt32()).IsEqualTo(0);
        await Assert.That(empty.GetProperty("items").GetArrayLength()).IsEqualTo(0);
    }

    /// <summary>
    /// ids는 중복을 뺀 수가 상한과 같으면 받고, 넘으면 400을 반환하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetVideos_IdsLimit_AcceptsMaxAndRejectsMore()
    {
        // Arrange
        // 상한만큼의 ID와, 하나 더 많은 ID를 준비합니다.
        await using var factory = new ApiFactory();
        HttpClient client = factory.CreateClient();
        List<string> ids = Enumerable.Range(0, 101).Select(i => $"video{i:000000}").ToList();
        string atLimit = string.Join(",", ids.Take(100).Append(ids[0]));
        string overLimit = string.Join(",", ids);

        // Act
        // 각각 요청합니다.
        JsonElement accepted = await GetJsonAsync(client, $"/videos?ids={atLimit}");
        JsonElement rejected = await GetJsonAsync(client, $"/videos?ids={overLimit}", HttpStatusCode.BadRequest);

        // Assert
        // 상한까지는 모두 답하고, 넘으면 ids 오류를 알려야 합니다.
        await Assert.That(accepted.GetProperty("missing").GetArrayLength()).IsEqualTo(100);
        await Assert.That(rejected.GetProperty("errors").TryGetProperty("ids", out _)).IsTrue();
    }

    /// <summary>
    /// 모르는 정렬 기준·상태이거나 ids를 다른 파라미터와 함께 쓰면 400을 반환하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetVideos_InvalidParameters_Returns400WithParameterName()
    {
        // Arrange
        // 빈 DB로 앱을 띄우고, 잘못된 요청과 오류가 가리켜야 할 파라미터를 짝짓습니다.
        await using var factory = new ApiFactory();
        HttpClient client = factory.CreateClient();
        (string Query, string Parameter)[] cases =
        [
            ("sort=title", "sort"),
            ("sort=--viewCount", "sort"),
            ("sort=", "sort"),
            ("status=Deleted", "status"),
            ("status=0", "status"),
            ("status=Available,Unavailable", "status"),
            ("sort=-status", "sort"),
            ("ids=a&channelId=c1", "ids"),
            ("ids=a&status=Available", "ids"),
            ("ids=a&sort=viewCount", "ids"),
            ("ids=a&limit=1", "ids"),
            ("ids=a&offset=0", "ids"),
        ];

        foreach ((string query, string parameter) in cases)
        {
            // Act
            // 잘못된 요청을 보냅니다.
            JsonElement json = await GetJsonAsync(client, $"/videos?{query}", HttpStatusCode.BadRequest);

            // Assert
            // 잘못된 파라미터를 가리켜야 합니다.
            await Assert.That(json.GetProperty("errors").TryGetProperty(parameter, out _)).IsTrue();
        }
    }

    /// <summary>
    /// 통계를 run마다 수집 시각 오름차순으로 반환하고, from/to를 run 시작 시각의 KST 날짜로 좁히는지 확인합니다.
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
    /// 이력 조회가 없는 영상·채널이면 404를, 있지만 기록이 없으면 빈 목록을 반환하는지 확인합니다.
    /// </summary>
    [Test]
    [Arguments("/videos", "history")]
    [Arguments("/videos", "metadata-history")]
    [Arguments("/videos", "status-history")]
    [Arguments("/channels", "history")]
    [Arguments("/channels", "metadata-history")]
    [Arguments("/channels", "status-history")]
    public async Task GetHistory_UnknownOrEmpty_Returns404OrEmptyList(string collection, string history)
    {
        // Arrange
        // 이력 없이 영상 하나와 채널 하나만 넣습니다.
        await using var factory = new ApiFactory();
        await factory.SeedAsync(dbContext =>
        {
            dbContext.Videos.Add(NewVideo("known"));
            dbContext.Channels.Add(NewChannel("known"));
            return Task.CompletedTask;
        });
        HttpClient client = factory.CreateClient();

        // Act
        // 없는 ID와 있는 ID로 요청합니다.
        using HttpResponseMessage unknown = await client.GetAsync($"{collection}/unknown/{history}");
        JsonElement empty = await GetJsonAsync(client, $"{collection}/known/{history}");

        // Assert
        // 없는 ID는 404, 있는 ID는 빈 목록이어야 합니다.
        await Assert.That(unknown.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
        await Assert.That(empty.ValueKind).IsEqualTo(JsonValueKind.Array);
        await Assert.That(empty.GetArrayLength()).IsEqualTo(0);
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
    /// 채널 목록이 마지막 성공 run과 요약 필드를 내보내고, 소스에 있는 영상만 세는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetChannels_NoParameters_ReturnsSummaryAndTrackedVideoCount()
    {
        // Arrange
        // 상태가 서로 다른 영상 셋을 올린 채널과, 영상이 없는 채널을 넣습니다.
        await using var factory = new ApiFactory();
        await factory.SeedAsync(dbContext =>
        {
            dbContext.Runs.Add(NewRun(Published));
            dbContext.Runs.Add(NewRun(Published.AddDays(1), RunStatus.Failed));
            dbContext.Channels.Add(new Channel
            {
                ChannelId = "c1",
                Metadata = new ChannelMetadata("Ch", "Desc", "@ch", Published),
                SubscriberCount = 5,
                HiddenSubscriberCount = false,
                ViewCount = 100,
                VideoCount = 9,
                UpdatedAt = DateTime.UtcNow,
            });
            dbContext.Channels.Add(NewChannel("c2", viewCount: 50));
            dbContext.Videos.Add(NewVideo("v1", viewCount: 1000));
            dbContext.Videos.Add(NewVideo("v2", status: TrackingStatus.Unavailable));
            dbContext.Videos.Add(NewVideo("v3", status: TrackingStatus.Untracked));
            return Task.CompletedTask;
        });

        // Act
        // 조건 없이 목록을 요청합니다.
        JsonElement json = await GetJsonAsync(factory.CreateClient(), "/channels");

        // Assert
        // 마지막 성공 run과 요약 필드만 있고, 조회수는 영상의 합이 아니라 채널 전체의 값이어야 합니다.
        await Assert.That(json.GetProperty("runId").GetInt32()).IsEqualTo(1);
        await Assert.That(json.GetProperty("collectedAt").GetString()).IsEqualTo("2024-01-02T03:04:05Z");
        await Assert.That(json.GetProperty("total").GetInt32()).IsEqualTo(2);
        await Assert.That(json.GetProperty("items")[0].GetRawText()).IsEqualTo(
            """{"channelId":"c1","title":"Ch","customUrl":"@ch","publishedAt":"2024-01-02T03:04:05Z","subscriberCount":5,"hiddenSubscriberCount":false,"viewCount":100,"videoCount":9,"trackedVideoCount":2,"status":"Available"}""");
        await Assert.That(json.GetProperty("items")[1].GetProperty("trackedVideoCount").GetInt32()).IsEqualTo(0);
    }

    /// <summary>
    /// 채널을 정렬 기준과 방향, 추적 상태, 페이지에 맞게 반환하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetChannels_SortStatusAndPaging_OrdersFiltersAndSlices()
    {
        // Arrange
        // 기준마다 순서가 다르고, 같은 값(b, a)과 빈 값(n)이 섞인 채널을 넣습니다.
        await using var factory = new ApiFactory();
        await factory.SeedAsync(dbContext =>
        {
            dbContext.Channels.Add(NewChannel("n", status: TrackingStatus.Untracked));
            dbContext.Channels.Add(NewChannel("b", 20, 5, 1));
            dbContext.Channels.Add(NewChannel("a", 20, 5, 1));
            dbContext.Channels.Add(NewChannel("c", 30, 1, 9));
            dbContext.Channels.Add(NewChannel("d", 10, 9, 5, TrackingStatus.Unavailable));
            foreach (string videoId in new[] { "d1", "d2", "d3", "c1", "c2", "a1", "b1" })
                dbContext.Videos.Add(NewVideo(videoId, channelId: videoId[..1]));
            return Task.CompletedTask;
        });
        HttpClient client = factory.CreateClient();

        // 요청과, 나와야 할 채널 순서를 짝짓습니다.
        (string Query, string Order)[] cases =
        [
            ("", "c,a,b,d,n"),
            ("?sort=-viewCount", "c,a,b,d,n"),
            ("?sort=viewCount", "d,a,b,c,n"),
            ("?sort=-subscriberCount", "d,a,b,c,n"),
            ("?sort=subscriberCount", "c,a,b,d,n"),
            ("?sort=-videoCount", "c,d,a,b,n"),
            ("?sort=videoCount", "a,b,d,c,n"),
            ("?sort=-trackedVideoCount", "d,c,a,b,n"),
            ("?sort=trackedVideoCount", "n,a,b,c,d"),
            ("?status=Available", "c,a,b"),
            ("?status=Unavailable", "d"),
            ("?limit=2&offset=1", "a,b"),
            ("?limit=0", "c"),
            ("?limit=1000&offset=-1", "c,a,b,d,n"),
            ("?offset=5", ""),
        ];

        foreach ((string query, string order) in cases)
        {
            // Act
            // 목록을 요청합니다.
            JsonElement json = await GetJsonAsync(client, $"/channels{query}");

            // Assert
            // 순서가 맞고, total은 상태로만 거른 수여야 합니다.
            await Assert.That(string.Join(",", json.GetProperty("items").EnumerateArray()
                .Select(e => e.GetProperty("channelId").GetString()))).IsEqualTo(order);
            await Assert.That(json.GetProperty("total").GetInt32())
                .IsEqualTo(query.StartsWith("?status", StringComparison.Ordinal) ? order.Split(',').Length : 5);
        }
    }

    /// <summary>
    /// 수집 전에는 빈 채널 목록을, 모르는 정렬 기준·상태면 400을 반환하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetChannels_EmptyOrInvalidParameters_ReturnsEmptyOr400()
    {
        // Arrange
        // 빈 DB로 앱을 띄우고, 잘못된 요청과 오류가 가리켜야 할 파라미터를 짝짓습니다.
        await using var factory = new ApiFactory();
        HttpClient client = factory.CreateClient();
        (string Query, string Parameter)[] cases =
        [
            ("sort=likeCount", "sort"),
            ("sort=", "sort"),
            ("status=available", "status"),
            ("status=0", "status"),
        ];

        // Act
        // 조건 없이 목록을 요청합니다.
        JsonElement empty = await GetJsonAsync(client, "/channels");

        // Assert
        // run 정보는 null, 목록은 비어 있어야 합니다.
        await Assert.That(empty.GetProperty("runId").ValueKind).IsEqualTo(JsonValueKind.Null);
        await Assert.That(empty.GetProperty("total").GetInt32()).IsEqualTo(0);
        await Assert.That(empty.GetProperty("items").GetArrayLength()).IsEqualTo(0);

        foreach ((string query, string parameter) in cases)
        {
            // Act
            // 잘못된 요청을 보냅니다.
            JsonElement json = await GetJsonAsync(client, $"/channels?{query}", HttpStatusCode.BadRequest);

            // Assert
            // 잘못된 파라미터를 가리켜야 합니다.
            await Assert.That(json.GetProperty("errors").TryGetProperty(parameter, out _)).IsTrue();
        }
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
    /// 조회수 증가 순위가 비교할 run을 고르고, 비교할 수 있는 영상만 증가량 순으로 내보내는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetViewGrowth_Default_RanksComparableVideosByGrowth()
    {
        // Arrange
        // 끝 run의 7일 전 날짜에 성공 run 둘과 실패 run을, 다음 날 자정 직후에 성공 run을 넣습니다.
        DateTime[] startedAtKst =
        [
            new(2026, 12, 8, 9, 0, 0),
            new(2026, 12, 8, 23, 30, 0),
            new(2026, 12, 8, 23, 50, 0),
            new(2026, 12, 9, 0, 30, 0),
            new(2026, 12, 15, 9, 0, 0),
        ];
        await using var factory = new ApiFactory();
        await factory.SeedAsync(dbContext =>
        {
            foreach (DateTime kst in startedAtKst)
                dbContext.Runs.Add(NewRun(
                    KstDate.KstToUtc(kst), kst.Minute == 50 ? RunStatus.Failed : RunStatus.Succeeded));

            // 영상마다 시작 run(2)과 끝 run(5)의 통계를 넣습니다. 앞뒤 run의 통계는 순위에 쓰이면 안 됩니다.
            void Add(string videoId, long?[] from, long?[] to, DateTime? publishedAt = null)
            {
                dbContext.Videos.Add(new Video
                {
                    VideoId = videoId,
                    Metadata = MinimalMetadata with
                    {
                        PublishedAt = publishedAt ?? Published,
                        DurationSeconds = 141,
                        PrivacyStatus = "public",
                    },
                    UpdatedAt = DateTime.UtcNow,
                });
                foreach (long? views in from)
                    dbContext.VideoStatsHistories.Add(new VideoStatsHistory { VideoId = videoId, RunId = 2, ViewCount = views });
                foreach (long? views in to)
                    dbContext.VideoStatsHistories.Add(new VideoStatsHistory { VideoId = videoId, RunId = 5, ViewCount = views });
            }

            Add("b", [100], [150]);
            Add("a", [100], [150]);
            Add("top", [200], [290]);
            Add("down", [50], [40]);
            Add("new", [], [70], KstDate.KstToUtc(new DateTime(2026, 12, 10)));
            Add("late", [], [999]);
            Add("hidden", [5], [null]);
            Add("gone", [10], []);
            dbContext.VideoStatsHistories.Add(new VideoStatsHistory { VideoId = "a", RunId = 1, ViewCount = 1 });
            dbContext.VideoStatsHistories.Add(new VideoStatsHistory { VideoId = "a", RunId = 4, ViewCount = 149 });
            return Task.CompletedTask;
        });

        // Act
        // 조건 없이 순위를 요청합니다.
        JsonElement json = await GetJsonAsync(factory.CreateClient(), "/view-growth");

        // Assert
        // 7일 전 날짜의 마지막 성공 run과 비교하고, 새로 게시한 영상은 0부터 세며, 비교할 수 없는 영상은 빼야 합니다.
        await Assert.That(json.GetProperty("from").GetProperty("runId").GetInt32()).IsEqualTo(2);
        await Assert.That(json.GetProperty("from").GetProperty("collectedAt").GetString()).IsEqualTo("2026-12-08T14:30:00Z");
        await Assert.That(json.GetProperty("to").GetProperty("runId").GetInt32()).IsEqualTo(5);
        await Assert.That(string.Join(",", json.GetProperty("items").EnumerateArray()
                .Select(e => $"{e.GetProperty("videoId").GetString()}:{e.GetProperty("growth").GetInt64()}")))
            .IsEqualTo("top:90,new:70,a:50,b:50,down:-10");
        await Assert.That(json.GetProperty("total").GetInt32()).IsEqualTo(5);
        await Assert.That(json.GetProperty("excluded").GetInt32()).IsEqualTo(2);

        // 항목은 계약 필드만 담고, 새로 게시한 영상의 시작 조회수는 0이어야 합니다.
        JsonElement item = json.GetProperty("items")[1];
        await Assert.That(string.Join(",", item.EnumerateObject().Select(p => p.Name))).IsEqualTo(
            "videoId,title,channelId,channelTitle,publishedAt,durationSeconds,privacyStatus,status,fromViewCount,toViewCount,growth");
        await Assert.That(item.GetProperty("publishedAt").GetString()).IsEqualTo("2026-12-09T15:00:00Z");
        await Assert.That(item.GetProperty("durationSeconds").GetInt32()).IsEqualTo(141);
        await Assert.That(item.GetProperty("status").GetString()).IsEqualTo("Available");
        await Assert.That(item.GetProperty("fromViewCount").GetInt64()).IsEqualTo(0L);
        await Assert.That(item.GetProperty("toViewCount").GetInt64()).IsEqualTo(70L);
    }

    /// <summary>
    /// days와 to로 비교할 run을 날짜 기준으로 고르고, 오래된 run이 없으면 첫 run을 쓰는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetViewGrowth_DaysAndTo_PicksLastRunUpToEachDate()
    {
        // Arrange
        // KST 12월 1일, 8일, 9일(자정 직후), 15일에 수집한 영상을 넣습니다.
        DateTime[] startedAtKst =
        [
            new(2026, 12, 1, 9, 0, 0),
            new(2026, 12, 8, 23, 30, 0),
            new(2026, 12, 9, 0, 30, 0),
            new(2026, 12, 15, 9, 0, 0),
        ];
        await using var factory = new ApiFactory();
        await factory.SeedAsync(dbContext =>
        {
            foreach (DateTime kst in startedAtKst)
                dbContext.Runs.Add(NewRun(KstDate.KstToUtc(kst)));
            dbContext.Videos.Add(NewVideo("v1"));
            for (int runId = 1; runId <= startedAtKst.Length; runId++)
                dbContext.VideoStatsHistories.Add(
                    new VideoStatsHistory { VideoId = "v1", RunId = runId, ViewCount = runId * runId });
            return Task.CompletedTask;
        });
        HttpClient client = factory.CreateClient();

        // 요청과, 비교해야 할 시작·끝 run을 짝짓습니다.
        (string Query, int From, int To)[] cases =
        [
            ("", 2, 4),
            ("?days=6", 3, 4),
            ("?days=14", 1, 4),
            ("?days=100", 1, 4),
            ("?days=0", 3, 4),
            ("?days=2147483647", 1, 4),
            ("?days=1&to=2026-12-09", 2, 3),
            ("?to=2026-12-14", 1, 3),
            ("?days=20&to=2026-12-20", 1, 4),
        ];

        foreach ((string query, int from, int to) in cases)
        {
            // Act
            // 순위를 요청합니다.
            JsonElement json = await GetJsonAsync(client, $"/view-growth{query}");

            // Assert
            // 고른 run과 그 사이의 증가량이 맞아야 합니다.
            await Assert.That(json.GetProperty("from").GetProperty("runId").GetInt32()).IsEqualTo(from);
            await Assert.That(json.GetProperty("to").GetProperty("runId").GetInt32()).IsEqualTo(to);
            await Assert.That(json.GetProperty("items")[0].GetProperty("growth").GetInt64())
                .IsEqualTo((long)(to * to) - (from * from));
        }
    }

    /// <summary>
    /// 비교할 run이 둘이 안 되면 빈 순위를 반환하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetViewGrowth_FewerThanTwoRuns_ReturnsEmptyRanking()
    {
        // Arrange
        // 빈 DB와, 성공 run이 하나뿐인 DB를 준비합니다.
        await using var emptyFactory = new ApiFactory();
        await using var factory = new ApiFactory();
        await factory.SeedAsync(dbContext =>
        {
            dbContext.Runs.Add(NewRun(KstDate.KstToUtc(new DateTime(2026, 12, 8, 9, 0, 0))));
            dbContext.Videos.Add(NewVideo("v1"));
            dbContext.VideoStatsHistories.Add(new VideoStatsHistory { VideoId = "v1", RunId = 1, ViewCount = 10 });
            return Task.CompletedTask;
        });
        HttpClient client = factory.CreateClient();

        // Act
        // 수집 전, 첫 run 전 날짜, run 하나, 끝 날짜가 가장 늦은 경우를 요청합니다.
        JsonElement noRun = await GetJsonAsync(emptyFactory.CreateClient(), "/view-growth");
        JsonElement beforeFirst = await GetJsonAsync(client, "/view-growth?to=2026-12-07");
        JsonElement singleRun = await GetJsonAsync(client, "/view-growth");
        JsonElement farFuture = await GetJsonAsync(client, "/view-growth?to=9999-12-31");

        // Assert
        // run이 없으면 시작과 끝이 null이고, 하나뿐이면 둘이 같으며, 모두 순위가 비어야 합니다.
        foreach (JsonElement json in new[] { noRun, beforeFirst })
        {
            await Assert.That(json.GetProperty("from").ValueKind).IsEqualTo(JsonValueKind.Null);
            await Assert.That(json.GetProperty("to").ValueKind).IsEqualTo(JsonValueKind.Null);
        }

        foreach (JsonElement json in new[] { singleRun, farFuture })
        {
            await Assert.That(json.GetProperty("from").GetProperty("runId").GetInt32()).IsEqualTo(1);
            await Assert.That(json.GetProperty("to").GetProperty("runId").GetInt32()).IsEqualTo(1);
        }

        foreach (JsonElement json in new[] { noRun, beforeFirst, singleRun, farFuture })
        {
            await Assert.That(json.GetProperty("total").GetInt32()).IsEqualTo(0);
            await Assert.That(json.GetProperty("excluded").GetInt32()).IsEqualTo(0);
            await Assert.That(json.GetProperty("items").GetArrayLength()).IsEqualTo(0);
        }
    }

    /// <summary>
    /// limit를 범위 안으로 맞추고, 날짜 형식이 틀리면 400을 반환하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetViewGrowth_LimitAndInvalidDate_ClampsAndReturns400()
    {
        // Arrange
        // 증가량이 모두 다른 영상을 상한보다 많이 넣습니다.
        await using var factory = new ApiFactory();
        await factory.SeedAsync(dbContext =>
        {
            dbContext.Runs.Add(NewRun(Published));
            dbContext.Runs.Add(NewRun(Published.AddDays(7)));
            for (int i = 0; i < 120; i++)
            {
                dbContext.Videos.Add(NewVideo($"v{i:000}"));
                dbContext.VideoStatsHistories.Add(new VideoStatsHistory { VideoId = $"v{i:000}", RunId = 1, ViewCount = 0 });
                dbContext.VideoStatsHistories.Add(new VideoStatsHistory { VideoId = $"v{i:000}", RunId = 2, ViewCount = 1000 - i });
            }

            return Task.CompletedTask;
        });
        HttpClient client = factory.CreateClient();

        // Act
        // 기본값, 범위를 벗어난 limit, 틀린 날짜를 요청합니다.
        JsonElement defaults = await GetJsonAsync(client, "/view-growth");
        JsonElement tooMany = await GetJsonAsync(client, "/view-growth?limit=1000");
        JsonElement tooSmall = await GetJsonAsync(client, "/view-growth?limit=0");
        using HttpResponseMessage invalidDate = await client.GetAsync("/view-growth?to=2026-13-01");

        // Assert
        // limit는 1~100으로 맞추고, total은 자르기 전의 수이며, 틀린 날짜는 400이어야 합니다.
        await Assert.That(defaults.GetProperty("items").GetArrayLength()).IsEqualTo(10);
        await Assert.That(defaults.GetProperty("total").GetInt32()).IsEqualTo(120);
        await Assert.That(tooMany.GetProperty("items").GetArrayLength()).IsEqualTo(100);
        await Assert.That(VideoIdsOf(tooSmall)).IsEqualTo("v000");
        await Assert.That(invalidDate.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
    }

    /// <summary>
    /// 돌파 기록이 기준을 넘기 전후의 기록을 찾아, 최근에 넘은 순서로 계약대로 내보내는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetMilestones_Default_ReturnsCrossingsLatestFirst()
    {
        // Arrange
        // 10일 간격으로 성공한 run 넷을 넣습니다.
        const long Million = 1_000_000;
        var firstRunAt = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
        await using var factory = new ApiFactory();
        await factory.SeedAsync(dbContext =>
        {
            for (int i = 0; i < 4; i++)
                dbContext.Runs.Add(NewRun(firstRunAt.AddDays(i * 10)));

            // 영상마다 run 1부터 4까지의 조회수를 넣습니다. null이면 그 run에 기록이 없습니다.
            void Add(
                string videoId,
                long?[] views,
                DateTime? publishedAt = null,
                TrackingStatus status = TrackingStatus.Available)
            {
                dbContext.Videos.Add(new Video
                {
                    VideoId = videoId,
                    Metadata = MinimalMetadata with
                    {
                        PublishedAt = publishedAt ?? Published,
                        DurationSeconds = 141,
                        PrivacyStatus = "public",
                    },
                    ViewCount = views.Last(v => v is not null),
                    Status = status,
                    UpdatedAt = DateTime.UtcNow,
                });
                for (int i = 0; i < views.Length; i++)
                {
                    if (views[i] is not null)
                        dbContext.VideoStatsHistories.Add(
                            new VideoStatsHistory { VideoId = videoId, RunId = i + 1, ViewCount = views[i] });
                }
            }

            // 기준을 넘은 영상과, 순서를 가르는 경계의 영상을 넣습니다.
            Add("b", [1, 2, Million - 1, Million]);
            Add("a", [1, 2, 3, Million + 5]);
            Add("gap", [1, 2, null, Million]);
            Add("again", [1, Million, Million - 1, Million + 1]);
            Add("gone", [1, Million, null, null], status: TrackingStatus.Unavailable);
            Add("fresh", [null, null, null, Million * 2], firstRunAt.AddDays(15));
            Add("late", [null, null, null, Million * 3]);

            // 기준에 못 미치거나 다시 내려간 영상을 넣습니다.
            Add("below", [1, 2, 3, Million - 1]);
            Add("dropped", [1, Million, Million, Million - 1]);
            return Task.CompletedTask;
        });

        // Act
        // 조건 없이 돌파 기록을 요청합니다.
        JsonElement json = await GetJsonAsync(factory.CreateClient(), "/milestones");

        // Assert
        // 기준 미만이던 마지막 run이 늦은 순이고, 그런 기록이 없으면 게시 시각을 쓰며, 같으면 영상 ID순이어야 합니다.
        await Assert.That(string.Join(" ", json.GetProperty("items").EnumerateArray().Select(e =>
            {
                JsonElement below = e.GetProperty("lastBelow");
                string from = below.ValueKind == JsonValueKind.Null ? "-" : $"{below.GetProperty("runId").GetInt32()}";
                return $"{e.GetProperty("videoId").GetString()}:{from}>{e.GetProperty("firstReached").GetProperty("runId").GetInt32()}";
            })))
            .IsEqualTo("a:3>4 b:3>4 fresh:->4 gap:2>4 again:1>2 gone:1>2 late:->4");
        await Assert.That(json.GetProperty("views").GetInt64()).IsEqualTo(Million);
        await Assert.That(json.GetProperty("total").GetInt32()).IsEqualTo(7);
        await Assert.That(json.GetProperty("runId").GetInt32()).IsEqualTo(4);
        await Assert.That(json.GetProperty("collectedAt").GetString()).IsEqualTo("2026-12-01T00:00:00Z");

        // 항목은 계약 필드만 담고, 넘기 전후의 수집 시각과 조회수가 맞아야 합니다.
        JsonElement item = json.GetProperty("items")[1];
        await Assert.That(string.Join(",", item.EnumerateObject().Select(p => p.Name))).IsEqualTo(
            "videoId,title,channelId,channelTitle,publishedAt,durationSeconds,privacyStatus,status,viewCount,lastBelow,firstReached");
        await Assert.That(item.GetProperty("publishedAt").GetString()).IsEqualTo("2024-01-02T03:04:05Z");
        await Assert.That(item.GetProperty("viewCount").GetInt64()).IsEqualTo(Million);
        await Assert.That(item.GetProperty("lastBelow").GetRawText())
            .IsEqualTo("""{"runId":3,"collectedAt":"2026-11-21T00:00:00Z","viewCount":999999}""");
        await Assert.That(item.GetProperty("firstReached").GetRawText())
            .IsEqualTo("""{"runId":4,"collectedAt":"2026-12-01T00:00:00Z","viewCount":1000000}""");
        await Assert.That(json.GetProperty("items")[5].GetProperty("status").GetString()).IsEqualTo("Unavailable");
    }

    /// <summary>
    /// views로 기준을 바꾸고, limit와 offset을 범위 안으로 맞춰 페이지로 나누는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetMilestones_ViewsAndPaging_FiltersAndClamps()
    {
        // Arrange
        // 조회수가 1부터 120까지인 영상을 넣습니다. 모두 같은 run에서 0이었습니다.
        await using var factory = new ApiFactory();
        await factory.SeedAsync(dbContext =>
        {
            dbContext.Runs.Add(NewRun(Published));
            dbContext.Runs.Add(NewRun(Published.AddDays(1)));
            for (int i = 1; i <= 120; i++)
            {
                dbContext.Videos.Add(NewVideo($"v{i:000}", i));
                dbContext.VideoStatsHistories.Add(new VideoStatsHistory { VideoId = $"v{i:000}", RunId = 1, ViewCount = 0 });
                dbContext.VideoStatsHistories.Add(new VideoStatsHistory { VideoId = $"v{i:000}", RunId = 2, ViewCount = i });
            }

            return Task.CompletedTask;
        });
        HttpClient client = factory.CreateClient();

        // Act
        // 기준과 페이지를 바꿔 요청합니다.
        JsonElement few = await GetJsonAsync(client, "/milestones?views=119");
        JsonElement defaults = await GetJsonAsync(client, "/milestones?views=1");
        JsonElement tooMany = await GetJsonAsync(client, "/milestones?views=1&limit=1000&offset=-5");
        JsonElement page = await GetJsonAsync(client, "/milestones?views=1&limit=2&offset=118");
        JsonElement tooSmall = await GetJsonAsync(client, "/milestones?views=1&limit=0");
        JsonElement pastEnd = await GetJsonAsync(client, "/milestones?views=1&offset=120");

        // Assert
        // 기준과 같은 조회수도 담고, limit는 1~100으로 맞추며, total은 페이지로 나누기 전의 수여야 합니다.
        await Assert.That(VideoIdsOf(few)).IsEqualTo("v119,v120");
        await Assert.That(few.GetProperty("total").GetInt32()).IsEqualTo(2);
        await Assert.That(defaults.GetProperty("items").GetArrayLength()).IsEqualTo(50);
        await Assert.That(defaults.GetProperty("total").GetInt32()).IsEqualTo(120);
        await Assert.That(tooMany.GetProperty("items").GetArrayLength()).IsEqualTo(100);
        await Assert.That(VideoIdsOf(page)).IsEqualTo("v119,v120");
        await Assert.That(VideoIdsOf(tooSmall)).IsEqualTo("v001");
        await Assert.That(pastEnd.GetProperty("items").GetArrayLength()).IsEqualTo(0);
        await Assert.That(pastEnd.GetProperty("total").GetInt32()).IsEqualTo(120);
    }

    /// <summary>
    /// 수집 전에는 빈 기록을, 기준이 잘못되면 400을 반환하는지 확인합니다.
    /// </summary>
    [Test]
    public async Task GetMilestones_NoRunOrInvalidViews_ReturnsEmptyOr400()
    {
        // Arrange
        // 빈 DB로 앱을 띄웁니다.
        await using var factory = new ApiFactory();
        HttpClient client = factory.CreateClient();

        // Act
        // 조건 없는 요청과, 0, 음수, 숫자가 아닌 기준을 요청합니다.
        JsonElement empty = await GetJsonAsync(client, "/milestones");
        using HttpResponseMessage zero = await client.GetAsync("/milestones?views=0");
        using HttpResponseMessage negative = await client.GetAsync("/milestones?views=-1");
        using HttpResponseMessage notNumber = await client.GetAsync("/milestones?views=abc");

        // Assert
        // 수집 전이면 run이 null이고 목록이 비며, 틀린 기준은 모두 400이어야 합니다.
        await Assert.That(empty.GetProperty("runId").ValueKind).IsEqualTo(JsonValueKind.Null);
        await Assert.That(empty.GetProperty("collectedAt").ValueKind).IsEqualTo(JsonValueKind.Null);
        await Assert.That(empty.GetProperty("total").GetInt32()).IsEqualTo(0);
        await Assert.That(empty.GetProperty("items").GetArrayLength()).IsEqualTo(0);
        await Assert.That(zero.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
        await Assert.That(negative.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
        await Assert.That(notNumber.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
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
    /// 범위가 뒤집혔거나, from이 없거나, 없는 run이면 400을 반환하는지 확인합니다.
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
