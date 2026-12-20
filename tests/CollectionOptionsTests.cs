using Microsoft.Extensions.Configuration;
using YoutubeStatKeeper.Service;

namespace YoutubeStatKeeper.Tests;

/// <summary>
/// <see cref="CollectionOptions"/>의 설정 바인딩과 기본값을 검증하는 테스트입니다.
/// </summary>
public class CollectionOptionsTests
{
    /// <summary>
    /// Collection 섹션의 값을 모두 읽는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Bind_FromCollectionSection_ReadsAllValues()
    {
        // Arrange
        // Collection 섹션이 있는 설정을 준비합니다.
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Collection:TimeKst"] = "09:30",
                ["Collection:Interval"] = "06:00:00",
                ["Collection:RetryInterval"] = "00:30:00",
                ["Collection:MaxRunsPerSchedule"] = "2",
            })
            .Build();

        // Act
        // 설정을 바인딩합니다.
        CollectionOptions? options = configuration.GetSection(CollectionOptions.SectionName).Get<CollectionOptions>();

        // Assert
        // 설정한 값이 모두 들어와야 합니다.
        await Assert.That(options?.TimeKst).IsEqualTo(new TimeOnly(9, 30));
        await Assert.That(options?.Interval).IsEqualTo(TimeSpan.FromHours(6));
        await Assert.That(options?.RetryInterval).IsEqualTo(TimeSpan.FromMinutes(30));
        await Assert.That(options?.MaxRunsPerSchedule).IsEqualTo(2);
    }

    /// <summary>
    /// 기본값이 자정 기준 하루 간격, 1시간 재시도 간격, 예정 시각당 4회인지 확인합니다.
    /// </summary>
    [Test]
    public async Task Constructor_NoValues_DefaultsToDailyAtMidnightOneHourFourRuns()
    {
        // Act
        // 기본값으로 만듭니다.
        var options = new CollectionOptions();

        // Assert
        // 기본값이어야 합니다.
        await Assert.That(options.TimeKst).IsEqualTo(new TimeOnly(0, 0));
        await Assert.That(options.Interval).IsEqualTo(TimeSpan.FromDays(1));
        await Assert.That(options.RetryInterval).IsEqualTo(TimeSpan.FromHours(1));
        await Assert.That(options.MaxRunsPerSchedule).IsEqualTo(4);
    }

    /// <summary>
    /// 소스 이상 가드의 기본 하한이 절반인지 확인합니다.
    /// </summary>
    [Test]
    public async Task SourceShrinkThreshold_NoValue_DefaultsToHalf()
    {
        // Act & Assert
        // 기본값이 0.5여야 합니다.
        await Assert.That(new CollectionOptions().SourceShrinkThreshold).IsEqualTo(0.5);
    }
}
