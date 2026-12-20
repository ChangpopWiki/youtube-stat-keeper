using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YoutubeStatKeeper.Service.Data.Migrations;

/// <summary>
/// run의 스냅숏 날짜를 없애고, 예정 시각 이후의 run을 찾도록 시작 시각 인덱스를 둡니다.
/// 스냅숏 날짜는 시작 시각의 KST 날짜와 같았으므로 되돌릴 때 다시 계산합니다.
/// </summary>
public partial class IntervalSchedule : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_collection_runs_snapshot_date_status",
            table: "collection_runs");

        // 테이블을 다시 만들지 않고 열만 지웁니다(다시 만들면 외래 키 검사를 끄느라 트랜잭션 밖에서 실행되므로).
        migrationBuilder.Sql("ALTER TABLE collection_runs DROP COLUMN snapshot_date;");

        migrationBuilder.CreateIndex(
            name: "IX_collection_runs_started_at",
            table: "collection_runs",
            column: "started_at");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_collection_runs_started_at",
            table: "collection_runs");

        migrationBuilder.AddColumn<DateOnly>(
            name: "snapshot_date",
            table: "collection_runs",
            type: "TEXT",
            nullable: false,
            defaultValue: new DateOnly(1, 1, 1));

        // 스냅숏 날짜는 run을 시작한 KST 날짜였으므로 시작 시각에서 다시 계산합니다.
        migrationBuilder.Sql("UPDATE collection_runs SET snapshot_date = date(started_at, '+9 hours');");

        migrationBuilder.CreateIndex(
            name: "IX_collection_runs_snapshot_date_status",
            table: "collection_runs",
            columns: new[] { "snapshot_date", "status" });
    }
}
