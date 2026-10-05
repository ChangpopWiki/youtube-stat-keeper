using YoutubeStatKeeper.Service.Workers.Collection;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

public class CollectionServiceTests
{
    [Test]
    public async Task Chunk_SplitsCorrectly()
    {
        var source = Enumerable.Range(0, 105).ToList();
        var chunks = CollectionService.Chunk(source, 50).ToList();
        await Assert.That(chunks.Count).IsEqualTo(3);
        await Assert.That(chunks[0].Count).IsEqualTo(50);
        await Assert.That(chunks[1].Count).IsEqualTo(50);
        await Assert.That(chunks[2].Count).IsEqualTo(5);
    }

    [Test]
    public async Task Chunk_ExactMultiple()
    {
        var source = Enumerable.Range(0, 100).ToList();
        var chunks = CollectionService.Chunk(source, 50).ToList();
        await Assert.That(chunks.Count).IsEqualTo(2);
    }

    [Test]
    public async Task Chunk_Empty_ReturnsEmpty()
    {
        var chunks = CollectionService.Chunk(Array.Empty<int>(), 50).ToList();
        await Assert.That(chunks).IsEmpty();
    }
}
