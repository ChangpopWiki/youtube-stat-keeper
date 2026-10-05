using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace YoutubeStatKeeper.Core.Data;

// dotnet ef가 앱 호스트(Program.cs)를 실행하지 않고 마이그레이션을 만들 수 있게 한다.
// 연결 문자열은 마이그레이션 생성에만 쓰이며 실제 DB를 열지 않는다.
public class AppDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args) => new(
        new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite("Data Source=design-time.db")
            .Options);
}
