using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YoutubeStatKeeper.Service.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "channels",
                columns: table => new
                {
                    channel_id = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    title = table.Column<string>(type: "TEXT", nullable: false),
                    description = table.Column<string>(type: "TEXT", nullable: true),
                    custom_url = table.Column<string>(type: "TEXT", nullable: true),
                    published_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    subscriber_count = table.Column<long>(type: "INTEGER", nullable: true),
                    hidden_subscriber_count = table.Column<bool>(type: "INTEGER", nullable: true),
                    view_count = table.Column<long>(type: "INTEGER", nullable: true),
                    video_count = table.Column<long>(type: "INTEGER", nullable: true),
                    status = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    updated_at = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_channels", x => x.channel_id);
                });

            migrationBuilder.CreateTable(
                name: "collection_runs",
                columns: table => new
                {
                    id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    snapshot_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    trigger = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    started_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    finished_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    error = table.Column<string>(type: "TEXT", nullable: true),
                    source_count = table.Column<int>(type: "INTEGER", nullable: true),
                    video_count = table.Column<int>(type: "INTEGER", nullable: false),
                    new_video_count = table.Column<int>(type: "INTEGER", nullable: false),
                    video_metadata_change_count = table.Column<int>(type: "INTEGER", nullable: false),
                    channel_count = table.Column<int>(type: "INTEGER", nullable: false),
                    new_channel_count = table.Column<int>(type: "INTEGER", nullable: false),
                    channel_metadata_change_count = table.Column<int>(type: "INTEGER", nullable: false),
                    unavailable_transition_count = table.Column<int>(type: "INTEGER", nullable: false),
                    untracked_transition_count = table.Column<int>(type: "INTEGER", nullable: false),
                    quota_units = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_collection_runs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "videos",
                columns: table => new
                {
                    video_id = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    title = table.Column<string>(type: "TEXT", nullable: false),
                    channel_id = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    channel_title = table.Column<string>(type: "TEXT", nullable: false),
                    published_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    duration = table.Column<int>(type: "INTEGER", nullable: false),
                    tags = table.Column<string>(type: "TEXT", nullable: true),
                    description = table.Column<string>(type: "TEXT", nullable: true),
                    category_id = table.Column<string>(type: "TEXT", nullable: true),
                    privacy_status = table.Column<string>(type: "TEXT", maxLength: 20, nullable: true),
                    embeddable = table.Column<bool>(type: "INTEGER", nullable: true),
                    made_for_kids = table.Column<bool>(type: "INTEGER", nullable: true),
                    region_allowed = table.Column<string>(type: "TEXT", nullable: true),
                    region_blocked = table.Column<string>(type: "TEXT", nullable: true),
                    is_age_restricted = table.Column<bool>(type: "INTEGER", nullable: true),
                    scheduled_start_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    actual_start_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    actual_end_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    view_count = table.Column<long>(type: "INTEGER", nullable: true),
                    like_count = table.Column<long>(type: "INTEGER", nullable: true),
                    comment_count = table.Column<long>(type: "INTEGER", nullable: true),
                    status = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    updated_at = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_videos", x => x.video_id);
                });

            migrationBuilder.CreateTable(
                name: "channel_metadata_history",
                columns: table => new
                {
                    id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    channel_id = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    title = table.Column<string>(type: "TEXT", nullable: false),
                    description = table.Column<string>(type: "TEXT", nullable: true),
                    custom_url = table.Column<string>(type: "TEXT", nullable: true),
                    published_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    recorded_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    run_id = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_channel_metadata_history", x => x.id);
                    table.ForeignKey(
                        name: "FK_channel_metadata_history_channels_channel_id",
                        column: x => x.channel_id,
                        principalTable: "channels",
                        principalColumn: "channel_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_channel_metadata_history_collection_runs_run_id",
                        column: x => x.run_id,
                        principalTable: "collection_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "channel_stats_daily",
                columns: table => new
                {
                    channel_id = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    snapshot_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    subscriber_count = table.Column<long>(type: "INTEGER", nullable: true),
                    view_count = table.Column<long>(type: "INTEGER", nullable: true),
                    video_count = table.Column<long>(type: "INTEGER", nullable: true),
                    run_id = table.Column<int>(type: "INTEGER", nullable: false)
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
                name: "channel_status_history",
                columns: table => new
                {
                    id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    channel_id = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    status = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    recorded_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    run_id = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_channel_status_history", x => x.id);
                    table.ForeignKey(
                        name: "FK_channel_status_history_channels_channel_id",
                        column: x => x.channel_id,
                        principalTable: "channels",
                        principalColumn: "channel_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_channel_status_history_collection_runs_run_id",
                        column: x => x.run_id,
                        principalTable: "collection_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "video_metadata_history",
                columns: table => new
                {
                    id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    video_id = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    title = table.Column<string>(type: "TEXT", nullable: false),
                    channel_id = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    channel_title = table.Column<string>(type: "TEXT", nullable: false),
                    published_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    duration = table.Column<int>(type: "INTEGER", nullable: false),
                    tags = table.Column<string>(type: "TEXT", nullable: true),
                    description = table.Column<string>(type: "TEXT", nullable: true),
                    category_id = table.Column<string>(type: "TEXT", nullable: true),
                    privacy_status = table.Column<string>(type: "TEXT", maxLength: 20, nullable: true),
                    embeddable = table.Column<bool>(type: "INTEGER", nullable: true),
                    made_for_kids = table.Column<bool>(type: "INTEGER", nullable: true),
                    region_allowed = table.Column<string>(type: "TEXT", nullable: true),
                    region_blocked = table.Column<string>(type: "TEXT", nullable: true),
                    is_age_restricted = table.Column<bool>(type: "INTEGER", nullable: true),
                    scheduled_start_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    actual_start_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    actual_end_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    recorded_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    run_id = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_video_metadata_history", x => x.id);
                    table.ForeignKey(
                        name: "FK_video_metadata_history_collection_runs_run_id",
                        column: x => x.run_id,
                        principalTable: "collection_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_video_metadata_history_videos_video_id",
                        column: x => x.video_id,
                        principalTable: "videos",
                        principalColumn: "video_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "video_stats_daily",
                columns: table => new
                {
                    video_id = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    snapshot_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    view_count = table.Column<long>(type: "INTEGER", nullable: true),
                    like_count = table.Column<long>(type: "INTEGER", nullable: true),
                    comment_count = table.Column<long>(type: "INTEGER", nullable: true),
                    run_id = table.Column<int>(type: "INTEGER", nullable: false)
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

            migrationBuilder.CreateTable(
                name: "video_status_history",
                columns: table => new
                {
                    id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    video_id = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    recorded_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    run_id = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_video_status_history", x => x.id);
                    table.ForeignKey(
                        name: "FK_video_status_history_collection_runs_run_id",
                        column: x => x.run_id,
                        principalTable: "collection_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_video_status_history_videos_video_id",
                        column: x => x.video_id,
                        principalTable: "videos",
                        principalColumn: "video_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_channel_metadata_history_channel_id",
                table: "channel_metadata_history",
                column: "channel_id");

            migrationBuilder.CreateIndex(
                name: "IX_channel_metadata_history_run_id",
                table: "channel_metadata_history",
                column: "run_id");

            migrationBuilder.CreateIndex(
                name: "IX_channel_stats_daily_run_id",
                table: "channel_stats_daily",
                column: "run_id");

            migrationBuilder.CreateIndex(
                name: "IX_channel_stats_daily_snapshot_date",
                table: "channel_stats_daily",
                column: "snapshot_date");

            migrationBuilder.CreateIndex(
                name: "IX_channel_status_history_channel_id",
                table: "channel_status_history",
                column: "channel_id");

            migrationBuilder.CreateIndex(
                name: "IX_channel_status_history_run_id",
                table: "channel_status_history",
                column: "run_id");

            migrationBuilder.CreateIndex(
                name: "IX_collection_runs_snapshot_date_status",
                table: "collection_runs",
                columns: new[] { "snapshot_date", "status" });

            migrationBuilder.CreateIndex(
                name: "UX_collection_runs_running",
                table: "collection_runs",
                column: "status",
                unique: true,
                filter: "\"status\" = 'Running'");

            migrationBuilder.CreateIndex(
                name: "IX_video_metadata_history_run_id",
                table: "video_metadata_history",
                column: "run_id");

            migrationBuilder.CreateIndex(
                name: "IX_video_metadata_history_video_id",
                table: "video_metadata_history",
                column: "video_id");

            migrationBuilder.CreateIndex(
                name: "IX_video_stats_daily_run_id",
                table: "video_stats_daily",
                column: "run_id");

            migrationBuilder.CreateIndex(
                name: "IX_video_stats_daily_snapshot_date",
                table: "video_stats_daily",
                column: "snapshot_date");

            migrationBuilder.CreateIndex(
                name: "IX_video_status_history_run_id",
                table: "video_status_history",
                column: "run_id");

            migrationBuilder.CreateIndex(
                name: "IX_video_status_history_video_id",
                table: "video_status_history",
                column: "video_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "channel_metadata_history");

            migrationBuilder.DropTable(
                name: "channel_stats_daily");

            migrationBuilder.DropTable(
                name: "channel_status_history");

            migrationBuilder.DropTable(
                name: "video_metadata_history");

            migrationBuilder.DropTable(
                name: "video_stats_daily");

            migrationBuilder.DropTable(
                name: "video_status_history");

            migrationBuilder.DropTable(
                name: "channels");

            migrationBuilder.DropTable(
                name: "collection_runs");

            migrationBuilder.DropTable(
                name: "videos");
        }
    }
}
