using Microsoft.Extensions.Configuration;
using YoutubeStatKeeper.Service.Workers;

namespace YoutubeStatKeeper.Tests.Workers.Collection;

public class CollectionOptionsTests
{
    [Test]
    public async Task Bind_FromCollectionSection_ReadsAllValues()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Collection:TimeKst"] = "09:30",
                ["Collection:RetryInterval"] = "00:30:00",
                ["Collection:MaxRunsPerDay"] = "2",
            })
            .Build();

        var options = config.GetSection(CollectionOptions.SectionName).Get<CollectionOptions>()!;

        await Assert.That(options.TimeKst).IsEqualTo(new TimeOnly(9, 30));
        await Assert.That(options.RetryInterval).IsEqualTo(TimeSpan.FromMinutes(30));
        await Assert.That(options.MaxRunsPerDay).IsEqualTo(2);
    }

    [Test]
    public async Task Defaults_AreMidnightOneHourFourRuns()
    {
        var options = new CollectionOptions();

        await Assert.That(options.TimeKst).IsEqualTo(new TimeOnly(0, 0));
        await Assert.That(options.RetryInterval).IsEqualTo(TimeSpan.FromHours(1));
        await Assert.That(options.MaxRunsPerDay).IsEqualTo(4);
    }

    [Test]
    public async Task SourceShrinkThreshold_DefaultsToHalf()
    {
        await Assert.That(new CollectionOptions().SourceShrinkThreshold).IsEqualTo(0.5);
    }
}
