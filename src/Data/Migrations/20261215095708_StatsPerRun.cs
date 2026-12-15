using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YoutubeStatKeeper.Service.Data.Migrations;

/// <summary>
/// 통계 테이블의 키를 (대상, 스냅숏 날짜)에서 (대상, run)으로 바꿉니다.
/// 기존 행은 이미 자기 날짜를 마지막으로 쓴 run을 가리키므로 그대로 옮깁니다.
/// </summary>
public partial class StatsPerRun : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // run 단위 통계 이력 테이블을 만듭니다.
        migrationBuilder.CreateTable(
            name: "channel_stats_history",
            columns: table => new
            {
                channel_id = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                run_id = table.Column<int>(type: "INTEGER", nullable: false),
                subscriber_count = table.Column<long>(type: "INTEGER", nullable: true),
                view_count = table.Column<long>(type: "INTEGER", nullable: true),
                video_count = table.Column<long>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_channel_stats_history", x => new { x.channel_id, x.run_id });
                table.ForeignKey(
                    name: "FK_channel_stats_history_channels_channel_id",
                    column: x => x.channel_id,
                    principalTable: "channels",
                    principalColumn: "channel_id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_channel_stats_history_collection_runs_run_id",
                    column: x => x.run_id,
                    principalTable: "collection_runs",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "video_stats_history",
            columns: table => new
            {
                video_id = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                run_id = table.Column<int>(type: "INTEGER", nullable: false),
                view_count = table.Column<long>(type: "INTEGER", nullable: true),
                like_count = table.Column<long>(type: "INTEGER", nullable: true),
                comment_count = table.Column<long>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_video_stats_history", x => new { x.video_id, x.run_id });
                table.ForeignKey(
                    name: "FK_video_stats_history_collection_runs_run_id",
                    column: x => x.run_id,
                    principalTable: "collection_runs",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_video_stats_history_videos_video_id",
                    column: x => x.video_id,
                    principalTable: "videos",
                    principalColumn: "video_id",
                    onDelete: ReferentialAction.Cascade);
            });

        // 일일 통계 행을 옮깁니다. 날짜마다 한 행이고 그 행을 쓴 run이 하나이므로 새 키에서도 겹치지 않습니다.
        migrationBuilder.Sql(
            """
            INSERT INTO channel_stats_history (channel_id, run_id, subscriber_count, view_count, video_count)
            SELECT channel_id, run_id, subscriber_count, view_count, video_count FROM channel_stats_daily;
            """);
        migrationBuilder.Sql(
            """
            INSERT INTO video_stats_history (video_id, run_id, view_count, like_count, comment_count)
            SELECT video_id, run_id, view_count, like_count, comment_count FROM video_stats_daily;
            """);

        // 일일 통계 테이블을 지웁니다.
        migrationBuilder.DropTable(
            name: "channel_stats_daily");

        migrationBuilder.DropTable(
            name: "video_stats_daily");

        // run별 조회용 인덱스를 둡니다.
        migrationBuilder.CreateIndex(
            name: "IX_channel_stats_history_run_id",
            table: "channel_stats_history",
            column: "run_id");

        migrationBuilder.CreateIndex(
            name: "IX_video_stats_history_run_id",
            table: "video_stats_history",
            column: "run_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // 일일 통계 테이블을 만듭니다.
        migrationBuilder.CreateTable(
            name: "channel_stats_daily",
            columns: table => new
            {
                channel_id = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                snapshot_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                run_id = table.Column<int>(type: "INTEGER", nullable: false),
                subscriber_count = table.Column<long>(type: "INTEGER", nullable: true),
                video_count = table.Column<long>(type: "INTEGER", nullable: true),
                view_count = table.Column<long>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_channel_stats_daily", x => new { x.channel_id, x.snapshot_date });
                table.ForeignKey(
                    name: "FK_channel_stats_daily_channels_channel_id",
                    column: x => x.channel_id,
                    principalTable: "channels",
                    principalColumn: "channel_id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_channel_stats_daily_collection_runs_run_id",
                    column: x => x.run_id,
                    principalTable: "collection_runs",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "video_stats_daily",
            columns: table => new
            {
                video_id = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                snapshot_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                comment_count = table.Column<long>(type: "INTEGER", nullable: true),
                like_count = table.Column<long>(type: "INTEGER", nullable: true),
                run_id = table.Column<int>(type: "INTEGER", nullable: false),
                view_count = table.Column<long>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_video_stats_daily", x => new { x.video_id, x.snapshot_date });
                table.ForeignKey(
                    name: "FK_video_stats_daily_collection_runs_run_id",
                    column: x => x.run_id,
                    principalTable: "collection_runs",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_video_stats_daily_videos_video_id",
                    column: x => x.video_id,
                    principalTable: "videos",
                    principalColumn: "video_id",
                    onDelete: ReferentialAction.Cascade);
            });

        // run 단위 통계 이력을 날짜마다 마지막 run의 행 하나로 줄여 옮깁니다(같은 날 다시 수집하면 덮어쓰던 규칙대로).
        migrationBuilder.Sql(
            """
            INSERT INTO channel_stats_daily (channel_id, snapshot_date, run_id, subscriber_count, video_count, view_count)
            SELECT s.channel_id, r.snapshot_date, s.run_id, s.subscriber_count, s.video_count, s.view_count
            FROM channel_stats_history s JOIN collection_runs r ON r.id = s.run_id
            WHERE s.run_id = (
                SELECT MAX(s2.run_id)
                FROM channel_stats_history s2 JOIN collection_runs r2 ON r2.id = s2.run_id
                WHERE s2.channel_id = s.channel_id AND r2.snapshot_date = r.snapshot_date);
            """);
        migrationBuilder.Sql(
            """
            INSERT INTO video_stats_daily (video_id, snapshot_date, comment_count, like_count, run_id, view_count)
            SELECT s.video_id, r.snapshot_date, s.comment_count, s.like_count, s.run_id, s.view_count
            FROM video_stats_history s JOIN collection_runs r ON r.id = s.run_id
            WHERE s.run_id = (
                SELECT MAX(s2.run_id)
                FROM video_stats_history s2 JOIN collection_runs r2 ON r2.id = s2.run_id
                WHERE s2.video_id = s.video_id AND r2.snapshot_date = r.snapshot_date);
            """);

        // run 단위 통계 이력 테이블을 지웁니다.
        migrationBuilder.DropTable(
            name: "channel_stats_history");

        migrationBuilder.DropTable(
            name: "video_stats_history");

        // 일일 통계 테이블의 인덱스를 둡니다.
        migrationBuilder.CreateIndex(
            name: "IX_channel_stats_daily_run_id",
            table: "channel_stats_daily",
            column: "run_id");

        migrationBuilder.CreateIndex(
            name: "IX_channel_stats_daily_snapshot_date",
            table: "channel_stats_daily",
            column: "snapshot_date");

        migrationBuilder.CreateIndex(
            name: "IX_video_stats_daily_run_id",
            table: "video_stats_daily",
            column: "run_id");

        migrationBuilder.CreateIndex(
            name: "IX_video_stats_daily_snapshot_date",
            table: "video_stats_daily",
            column: "snapshot_date");
    }
}
