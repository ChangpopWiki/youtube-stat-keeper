using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YoutubeStatKeeper.Service.Data.Migrations;

/// <summary>
/// 영상의 현재 상태에 가장 큰 썸네일의 URL을 둡니다. 기존 영상은 다음 수집에서 채워집니다.
/// </summary>
public partial class VideoThumbnailUrl : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "thumbnail_url",
            table: "videos",
            type: "TEXT",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // 테이블을 다시 만들지 않고 열만 지웁니다(다시 만들면 외래 키 검사를 끄느라 트랜잭션 밖에서 실행되므로).
        migrationBuilder.Sql("ALTER TABLE videos DROP COLUMN thumbnail_url;");
    }
}
