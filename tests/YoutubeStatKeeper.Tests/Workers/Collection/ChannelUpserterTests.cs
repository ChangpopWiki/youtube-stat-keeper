using YoutubeStatKeeper.Core.Models;
using YoutubeStatKeeper.Core.YouTube;
using YoutubeStatKeeper.Service.Workers.Collection;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

public class ChannelUpserterTests
{
    private static Channel BaseChannel() => new()
    {
        ChannelId = "ch1",
        Title = "Title",
        Description = "desc",
        CustomUrl = "@chan",
        PublishedAt = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
    };

    private static ChannelDto BaseChannelDto() => new(
        ChannelId: "ch1",
        Title: "Title",
        Description: "desc",
        CustomUrl: "@chan",
        PublishedAt: new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        SubscriberCount: 100,
        ViewCount: 1000,
        VideoCount: 10
    );

    [Test]
    public async Task HasMetadataChanged_Channel_NoChange_ReturnsFalse()
    {
        var ch = BaseChannel();
        var dto = BaseChannelDto();
        await Assert.That(ChannelUpserter.HasMetadataChanged(ch, dto)).IsFalse();
    }

    [Test]
    public async Task HasMetadataChanged_Channel_TitleChange_ReturnsTrue()
    {
        var ch = BaseChannel();
        var dto = BaseChannelDto() with { Title = "Changed" };
        await Assert.That(ChannelUpserter.HasMetadataChanged(ch, dto)).IsTrue();
    }

    [Test]
    public async Task HasMetadataChanged_Channel_DescriptionChange_ReturnsTrue()
    {
        var ch = BaseChannel();
        var dto = BaseChannelDto() with { Description = "changed" };
        await Assert.That(ChannelUpserter.HasMetadataChanged(ch, dto)).IsTrue();
    }

    [Test]
    public async Task HasMetadataChanged_Channel_CustomUrlChange_ReturnsTrue()
    {
        var ch = BaseChannel();
        var dto = BaseChannelDto() with { CustomUrl = "@changed" };
        await Assert.That(ChannelUpserter.HasMetadataChanged(ch, dto)).IsTrue();
    }

    [Test]
    public async Task HasMetadataChanged_Channel_PublishedAtChange_ReturnsTrue()
    {
        var ch = BaseChannel();
        var dto = BaseChannelDto() with { PublishedAt = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc) };
        await Assert.That(ChannelUpserter.HasMetadataChanged(ch, dto)).IsTrue();
    }
}
