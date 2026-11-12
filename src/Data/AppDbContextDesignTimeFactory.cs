using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace YoutubeStatKeeper.Service.Data;

/// <summary>
/// dotnet ef가 앱 호스트(Program.cs)를 실행하지 않고 마이그레이션을 만들 수 있게 하는 디자인 타임 팩터리입니다.
/// </summary>
public class AppDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    /// <summary>
    /// dotnet ef 도구가 마이그레이션을 만들 때 호출하며, 여기서는 SQLite 공급자를 쓰는 컨텍스트를 만듭니다.
    /// 연결 문자열은 마이그레이션 생성에만 쓰이며 실제 DB를 열지 않습니다.
    /// </summary>
    /// <param name="args">도구가 넘긴 인수.</param>
    /// <returns>디자인 타임용 DB 컨텍스트.</returns>
    public AppDbContext CreateDbContext(string[] args) => new(
        new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite("Data Source=design-time.db")
            .Options);
}
