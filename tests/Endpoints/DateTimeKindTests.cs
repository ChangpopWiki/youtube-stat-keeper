using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Service.Data;
using YoutubeStatKeeper.Service.Models;

namespace YoutubeStatKeeper.Tests.Endpoints;

/// <summary>
/// DB에서 읽은 DateTime이 UTC Kind로 지정되는지 검증하는 테스트입니다.
/// </summary>
public class DateTimeKindTests : IDisposable
{
    // 테스트마다 새로 만드는 임시 데이터베이스
    private readonly TestDatabase database = new();

    /// <summary>
    /// 저장했다가 다시 읽은 시각이 UTC Kind이고 값이 그대로인지 확인합니다.
    /// </summary>
    [Test]
    public async Task ReadBack_DateTimes_AreUtcKind()
    {
        // Arrange
        // UTC 시각을 담은 영상을 저장합니다.
        var publishedAt = new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        await using (AppDbContext dbContext = database.CreateContext())
        {
            await dbContext.Database.MigrateAsync();
            dbContext.Videos.Add(new Video
            {
                VideoId = "v1",
                Metadata = new VideoMetadata("Title", "c1", "Ch", publishedAt, 0),
                UpdatedAt = new DateTime(2026, 10, 5, 0, 0, 0, DateTimeKind.Utc),
            });
            await dbContext.SaveChangesAsync();
        }

        // Act
        // 새 컨텍스트로 다시 읽습니다.
        await using AppDbContext verifyContext = database.CreateContext();
        Video video = await verifyContext.Videos.AsNoTracking().SingleAsync();

        // Assert
        // 모든 시각이 UTC Kind이고 값이 그대로이며, 없던 값은 null로 남아야 합니다.
        await Assert.That(video.UpdatedAt.Kind).IsEqualTo(DateTimeKind.Utc);
        await Assert.That(video.Metadata.PublishedAt?.Kind).IsEqualTo(DateTimeKind.Utc);
        await Assert.That(video.Metadata.PublishedAt).IsEqualTo(publishedAt);
        await Assert.That(video.Metadata.ScheduledStartAt).IsNull();
    }

    /// <summary>
    /// 테스트 프레임워크가 테스트를 마친 뒤 호출하며, 여기서는 임시 데이터베이스를 지웁니다.
    /// </summary>
    public void Dispose()
    {
        database.Dispose();
    }
}
