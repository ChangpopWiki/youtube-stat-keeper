using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.YouTube;
using YoutubeStatKeeper.Service.Workers.Collection;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

public class VideoUpserterTests
{
    private static Video BaseVideo() => new()
    {
        VideoId = "vid1",
        Title = "Title",
        ChannelId = "ch1",
        ChannelTitle = "Chan",
        PublishedAt = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        Duration = 100,
        Tags = "a,b",
        Description = "desc",
        CategoryId = "10",
    };

    private static VideoDto BaseVideoDto() => new(
        VideoId: "vid1",
        Title: "Title",
        ChannelId: "ch1",
        ChannelTitle: "Chan",
        PublishedAt: new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        DurationSeconds: 100,
        Tags: "a,b",
        Description: "desc",
        CategoryId: "10",
        ViewCount: 1,
        LikeCount: 2,
        CommentCount: 3
    );

    [Test]
    public async Task HasMetadataChanged_Video_NoChange_ReturnsFalse()
    {
        var video = BaseVideo();
        var dto = BaseVideoDto();
        await Assert.That(VideoUpserter.HasMetadataChanged(video, dto)).IsFalse();
    }

    [Test]
    [Arguments("Title")]
    [Arguments("ChannelId")]
    [Arguments("ChannelTitle")]
    [Arguments("Tags")]
    [Arguments("Description")]
    [Arguments("CategoryId")]
    public async Task HasMetadataChanged_Video_StringFieldChange_ReturnsTrue(string field)
    {
        var video = BaseVideo();
        var dto = BaseVideoDto() with
        {
            Title = field == "Title" ? "Changed" : dtoTitle(),
            ChannelId = field == "ChannelId" ? "changed" : dtoChannelId(),
            ChannelTitle = field == "ChannelTitle" ? "Changed" : dtoChannelTitle(),
            Tags = field == "Tags" ? "changed" : dtoTags(),
            Description = field == "Description" ? "changed" : dtoDesc(),
            CategoryId = field == "CategoryId" ? "99" : dtoCat(),
        };

        string dtoTitle() => BaseVideoDto().Title;
        string dtoChannelId() => BaseVideoDto().ChannelId;
        string dtoChannelTitle() => BaseVideoDto().ChannelTitle;
        string? dtoTags() => BaseVideoDto().Tags;
        string? dtoDesc() => BaseVideoDto().Description;
        string? dtoCat() => BaseVideoDto().CategoryId;

        await Assert.That(VideoUpserter.HasMetadataChanged(video, dto)).IsTrue();
    }

    [Test]
    public async Task HasMetadataChanged_Video_DurationChange_ReturnsTrue()
    {
        var video = BaseVideo();
        var dto = BaseVideoDto() with { DurationSeconds = 999 };
        await Assert.That(VideoUpserter.HasMetadataChanged(video, dto)).IsTrue();
    }

    [Test]
    public async Task HasMetadataChanged_Video_PublishedAtChange_ReturnsTrue()
    {
        var video = BaseVideo();
        var dto = BaseVideoDto() with { PublishedAt = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc) };
        await Assert.That(VideoUpserter.HasMetadataChanged(video, dto)).IsTrue();
    }
}
