using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using YoutubeStatKeeper.Core.Models;

namespace YoutubeStatKeeper.Tests.Endpoints;

public class ApiEndpointTests
{
    private static readonly DateTime Published = new(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    private static readonly VideoMetadata MinimalMetadata = new("Title", "c1", "Ch", null, 0);

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string url, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var res = await client.GetAsync(url);
        await Assert.That(res.StatusCode).IsEqualTo(expected);
        return JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private static CollectionRun NewRun(DateOnly snapshot, DateTime startedAt, CollectionRunStatus status = CollectionRunStatus.Succeeded) => new()
    {
        SnapshotDate = snapshot,
        Trigger = CollectionRunTrigger.Scheduled,
        Status = status,
        StartedAt = startedAt,
    };

    [Test]
    public async Task GetVideo_ReturnsContractShape()
    {
        await using var factory = new ApiFactory();
        await factory.SeedAsync(db =>
        {
            db.Videos.Add(new Video
            {
                VideoId = "v1",
                Metadata = new VideoMetadata("Title", "c1", "Ch", Published, 3723, Tags: "a,b", RegionAllowed: "JP,KR"),
                Status = CollectionStatus.Unavailable,
                UpdatedAt = DateTime.UtcNow,
            });
            return Task.CompletedTask;
        });

        var json = await GetJsonAsync(factory.CreateClient(), "/videos/v1");

        await Assert.That(json.GetProperty("videoId").GetString()).IsEqualTo("v1");
        await Assert.That(json.GetProperty("durationSeconds").GetInt32()).IsEqualTo(3723);
        await Assert.That(json.GetProperty("tags").EnumerateArray().Select(e => e.GetString()!).ToArray())
            .IsEquivalentTo(new[] { "a", "b" });
        await Assert.That(json.GetProperty("regionAllowed").GetArrayLength()).IsEqualTo(2);
        await Assert.That(json.GetProperty("regionBlocked").ValueKind).IsEqualTo(JsonValueKind.Null);
        await Assert.That(json.GetProperty("status").GetString()).IsEqualTo("Unavailable");
        await Assert.That(json.GetProperty("publishedAt").GetString()!.EndsWith('Z')).IsTrue();
        await Assert.That(json.TryGetProperty("updatedAt", out _)).IsFalse();
        await Assert.That(json.TryGetProperty("video", out _)).IsFalse();
        await Assert.That(json.TryGetProperty("duration", out _)).IsFalse();
    }

    [Test]
    public async Task GetVideo_NullTags_ReturnsEmptyArray()
    {
        await using var factory = new ApiFactory();
        await factory.SeedAsync(db =>
        {
            db.Videos.Add(new Video { VideoId = "v1", Metadata = MinimalMetadata, UpdatedAt = DateTime.UtcNow });
            return Task.CompletedTask;
        });

        var json = await GetJsonAsync(factory.CreateClient(), "/videos/v1");

        await Assert.That(json.GetProperty("tags").ValueKind).IsEqualTo(JsonValueKind.Array);
        await Assert.That(json.GetProperty("tags").GetArrayLength()).IsEqualTo(0);
    }

    [Test]
    public async Task GetVideo_Missing_Returns404()
    {
        await using var factory = new ApiFactory();
        var res = await factory.CreateClient().GetAsync("/videos/nope");
        await Assert.That(res.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task GetVideoHistory_FiltersByFromTo_OrderedAscending()
    {
        await using var factory = new ApiFactory();
        await factory.SeedAsync(db =>
        {
            db.CollectionRuns.Add(NewRun(new DateOnly(2026, 10, 1), Published));
            db.Videos.Add(new Video { VideoId = "v1", Metadata = MinimalMetadata, UpdatedAt = DateTime.UtcNow });
            foreach (var d in new[] { 3, 1, 2, 4 })
                db.VideoStatsDailies.Add(new VideoStatsDaily
                {
                    VideoId = "v1", SnapshotDate = new DateOnly(2026, 10, d), ViewCount = d * 10, RunId = 1,
                });
            return Task.CompletedTask;
        });
        var client = factory.CreateClient();

        var all = await GetJsonAsync(client, "/videos/v1/history");
        await Assert.That(all.GetArrayLength()).IsEqualTo(4);
        await Assert.That(all[0].GetProperty("snapshotDate").GetString()).IsEqualTo("2026-10-01");
        await Assert.That(all[0].GetProperty("runId").GetInt32()).IsEqualTo(1);
        await Assert.That(all[0].GetProperty("viewCount").GetInt64()).IsEqualTo(10L);

        var ranged = await GetJsonAsync(client, "/videos/v1/history?from=2026-10-02&to=2026-10-03");
        await Assert.That(ranged.EnumerateArray().Select(e => e.GetProperty("snapshotDate").GetString()!).ToArray())
            .IsEquivalentTo(new[] { "2026-10-02", "2026-10-03" });
    }

    [Test]
    public async Task GetVideoStatusHistory_ReturnsContractFields()
    {
        await using var factory = new ApiFactory();
        await factory.SeedAsync(db =>
        {
            db.CollectionRuns.Add(NewRun(new DateOnly(2026, 10, 1), Published));
            db.Videos.Add(new Video { VideoId = "v1", Metadata = MinimalMetadata, UpdatedAt = DateTime.UtcNow });
            db.VideoStatusHistories.Add(new VideoStatusHistory
            {
                VideoId = "v1", Status = CollectionStatus.Untracked, RecordedDate = new DateOnly(2026, 10, 1), RunId = 1,
            });
            return Task.CompletedTask;
        });

        var json = await GetJsonAsync(factory.CreateClient(), "/videos/v1/status-history");

        await Assert.That(json.GetArrayLength()).IsEqualTo(1);
        var item = json[0];
        await Assert.That(item.GetProperty("recordedDate").GetString()).IsEqualTo("2026-10-01");
        await Assert.That(item.GetProperty("status").GetString()).IsEqualTo("Untracked");
        await Assert.That(item.GetProperty("runId").GetInt32()).IsEqualTo(1);
        await Assert.That(item.TryGetProperty("id", out _)).IsFalse();
        await Assert.That(item.TryGetProperty("video", out _)).IsFalse();
    }

    [Test]
    public async Task GetChannel_ReturnsShape_And404()
    {
        await using var factory = new ApiFactory();
        await factory.SeedAsync(db =>
        {
            db.Channels.Add(new Channel
            {
                ChannelId = "c1", Metadata = new ChannelMetadata("Ch", null, null, Published), SubscriberCount = 5,
                Status = CollectionStatus.Available, UpdatedAt = DateTime.UtcNow,
            });
            return Task.CompletedTask;
        });
        var client = factory.CreateClient();

        var json = await GetJsonAsync(client, "/channels/c1");
        await Assert.That(json.GetProperty("channelId").GetString()).IsEqualTo("c1");
        await Assert.That(json.GetProperty("subscriberCount").GetInt64()).IsEqualTo(5L);
        await Assert.That(json.GetProperty("status").GetString()).IsEqualTo("Available");
        await Assert.That(json.GetProperty("publishedAt").GetString()!.EndsWith('Z')).IsTrue();
        await Assert.That(json.TryGetProperty("updatedAt", out _)).IsFalse();

        var res = await client.GetAsync("/channels/nope");
        await Assert.That(res.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task CollectionRuns_NewestFirst_DefaultLimit30_AndClamped()
    {
        await using var factory = new ApiFactory();
        var baseTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await factory.SeedAsync(db =>
        {
            for (var i = 0; i < 40; i++)
                db.CollectionRuns.Add(NewRun(new DateOnly(2026, 1, 1).AddDays(i), baseTime.AddDays(i)));
            return Task.CompletedTask;
        });
        var client = factory.CreateClient();

        var def = await GetJsonAsync(client, "/collection-runs");
        await Assert.That(def.GetArrayLength()).IsEqualTo(30);
        await Assert.That(def[0].GetProperty("id").GetInt32()).IsEqualTo(40);
        await Assert.That(def[0].GetProperty("startedAt").GetString()!.EndsWith('Z')).IsTrue();
        await Assert.That(def[0].GetProperty("status").GetString()).IsEqualTo("Succeeded");
        await Assert.That(def[0].GetProperty("trigger").GetString()).IsEqualTo("Scheduled");
        await Assert.That(def[29].GetProperty("id").GetInt32()).IsEqualTo(11);

        await Assert.That((await GetJsonAsync(client, "/collection-runs?limit=0")).GetArrayLength()).IsEqualTo(1);
        await Assert.That((await GetJsonAsync(client, "/collection-runs?limit=-5")).GetArrayLength()).IsEqualTo(1);
        await Assert.That((await GetJsonAsync(client, "/collection-runs?limit=5")).GetArrayLength()).IsEqualTo(5);
        await Assert.That((await GetJsonAsync(client, "/collection-runs?limit=100000")).GetArrayLength()).IsEqualTo(40);
    }

    [Test]
    public async Task Health_NoRuns_Returns503()
    {
        await using var factory = new ApiFactory();

        var json = await GetJsonAsync(factory.CreateClient(), "/health", HttpStatusCode.ServiceUnavailable);

        await Assert.That(json.GetProperty("status").GetString()).IsEqualTo("Unhealthy");
        await Assert.That(json.GetProperty("lastSucceededRun").ValueKind).IsEqualTo(JsonValueKind.Null);
    }

    [Test]
    public async Task Health_SucceededRunForTodayKst_Returns200()
    {
        await using var factory = new ApiFactory(timeKst: "00:00");
        var todayKst = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(9));
        await factory.SeedAsync(db =>
        {
            db.CollectionRuns.Add(NewRun(todayKst, DateTime.UtcNow));
            return Task.CompletedTask;
        });

        var json = await GetJsonAsync(factory.CreateClient(), "/health");

        await Assert.That(json.GetProperty("status").GetString()).IsEqualTo("Healthy");
        await Assert.That(json.GetProperty("expectedSnapshotDate").GetString()).IsEqualTo(todayKst.ToString("yyyy-MM-dd"));
        await Assert.That(json.GetProperty("lastSucceededRun").GetProperty("snapshotDate").GetString())
            .IsEqualTo(todayKst.ToString("yyyy-MM-dd"));
    }

    [Test]
    public async Task Health_OnlyFailedRunToday_Returns503()
    {
        await using var factory = new ApiFactory(timeKst: "00:00");
        var todayKst = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(9));
        await factory.SeedAsync(db =>
        {
            db.CollectionRuns.Add(NewRun(todayKst, DateTime.UtcNow, CollectionRunStatus.Failed));
            return Task.CompletedTask;
        });

        await GetJsonAsync(factory.CreateClient(), "/health", HttpStatusCode.ServiceUnavailable);
    }

    [Test]
    public async Task Startup_MissingApiKey_ThrowsOptionsValidationException()
    {
        await using var factory = new ApiFactory(apiKey: null);

        var ex = await Assert.That(() => { factory.CreateClient(); return Task.CompletedTask; })
            .Throws<OptionsValidationException>();
        await Assert.That(ex!.Message).Contains("YouTube:ApiKey");
    }
}
