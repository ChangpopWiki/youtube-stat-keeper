using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using YoutubeStatKeeper.Core.Models;

namespace YoutubeStatKeeper.Core.Data;

public class AppDbContext : DbContext
{
    public DbSet<CollectionRun> CollectionRuns => Set<CollectionRun>();
    public DbSet<Video> Videos => Set<Video>();
    public DbSet<VideoMetadataHistory> VideoMetadataHistories => Set<VideoMetadataHistory>();
    public DbSet<VideoStatsDaily> VideoStatsDailies => Set<VideoStatsDaily>();
    public DbSet<VideoStatusHistory> VideoStatusHistories => Set<VideoStatusHistory>();
    public DbSet<Channel> Channels => Set<Channel>();
    public DbSet<ChannelMetadataHistory> ChannelMetadataHistories => Set<ChannelMetadataHistory>();
    public DbSet<ChannelStatsDaily> ChannelStatsDailies => Set<ChannelStatsDaily>();
    public DbSet<ChannelStatusHistory> ChannelStatusHistories => Set<ChannelStatusHistory>();

    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    // SQLite는 DateTime을 Kind 없이 저장하므로, 읽을 때 UTC로 지정한다(직렬화 시 "Z" 표기).
    // 이 앱은 모든 시각을 UTC로 저장한다.
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<UtcDateTimeConverter>();
    }

    private sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        v => v,
        v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // CollectionRun
        modelBuilder.Entity<CollectionRun>(entity =>
        {
            entity.ToTable("collection_runs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.SnapshotDate).HasColumnName("snapshot_date");
            entity.Property(e => e.Trigger).HasColumnName("trigger").HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.StartedAt).HasColumnName("started_at");
            entity.Property(e => e.FinishedAt).HasColumnName("finished_at");
            entity.Property(e => e.Error).HasColumnName("error");
            entity.Property(e => e.SourceCount).HasColumnName("source_count");
            entity.Property(e => e.VideoCount).HasColumnName("video_count");
            entity.Property(e => e.NewVideoCount).HasColumnName("new_video_count");
            entity.Property(e => e.VideoMetadataChangeCount).HasColumnName("video_metadata_change_count");
            entity.Property(e => e.ChannelCount).HasColumnName("channel_count");
            entity.Property(e => e.NewChannelCount).HasColumnName("new_channel_count");
            entity.Property(e => e.ChannelMetadataChangeCount).HasColumnName("channel_metadata_change_count");
            entity.Property(e => e.UnavailableTransitionCount).HasColumnName("unavailable_transition_count");
            entity.Property(e => e.UntrackedTransitionCount).HasColumnName("untracked_transition_count");
            entity.Property(e => e.QuotaUnits).HasColumnName("quota_units");

            entity.HasIndex(e => new { e.SnapshotDate, e.Status });

            // 동시에 실행 중인 run은 하나뿐이다 — 상주 서비스와 즉시 수집 CLI의 동시 쓰기 방지
            entity.HasIndex(e => e.Status)
                .IsUnique()
                .HasFilter("\"status\" = 'Running'")
                .HasDatabaseName("UX_collection_runs_running");
        });

        // Video
        modelBuilder.Entity<Video>(entity =>
        {
            entity.ToTable("videos");
            entity.HasKey(e => e.VideoId);
            entity.Property(e => e.VideoId).HasColumnName("video_id").HasMaxLength(20);
            entity.Property(e => e.Title).HasColumnName("title");
            entity.Property(e => e.ChannelId).HasColumnName("channel_id").HasMaxLength(30);
            entity.Property(e => e.ChannelTitle).HasColumnName("channel_title");
            entity.Property(e => e.PublishedAt).HasColumnName("published_at");
            entity.Property(e => e.Duration).HasColumnName("duration");
            entity.Property(e => e.Tags).HasColumnName("tags");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.CategoryId).HasColumnName("category_id");
            ConfigureVideoExtendedMetadata(entity);
            entity.Property(e => e.ViewCount).HasColumnName("view_count");
            entity.Property(e => e.LikeCount).HasColumnName("like_count");
            entity.Property(e => e.CommentCount).HasColumnName("comment_count");
            entity.Property(e => e.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
        });

        // VideoMetadataHistory
        modelBuilder.Entity<VideoMetadataHistory>(entity =>
        {
            entity.ToTable("video_metadata_history");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.VideoId).HasColumnName("video_id").HasMaxLength(20);
            entity.Property(e => e.Title).HasColumnName("title");
            entity.Property(e => e.ChannelId).HasColumnName("channel_id").HasMaxLength(30);
            entity.Property(e => e.ChannelTitle).HasColumnName("channel_title");
            entity.Property(e => e.PublishedAt).HasColumnName("published_at");
            entity.Property(e => e.Duration).HasColumnName("duration");
            entity.Property(e => e.Tags).HasColumnName("tags");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.CategoryId).HasColumnName("category_id");
            ConfigureVideoExtendedMetadata(entity);
            entity.Property(e => e.RecordedDate).HasColumnName("recorded_date");
            ConfigureRunReference(entity);

            entity.HasOne(e => e.Video)
                .WithMany()
                .HasForeignKey(e => e.VideoId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => e.VideoId);
        });

        // VideoStatsDaily
        modelBuilder.Entity<VideoStatsDaily>(entity =>
        {
            entity.ToTable("video_stats_daily");
            entity.HasKey(e => new { e.VideoId, e.SnapshotDate });
            entity.Property(e => e.VideoId).HasColumnName("video_id").HasMaxLength(20);
            entity.Property(e => e.SnapshotDate).HasColumnName("snapshot_date");
            entity.Property(e => e.ViewCount).HasColumnName("view_count");
            entity.Property(e => e.LikeCount).HasColumnName("like_count");
            entity.Property(e => e.CommentCount).HasColumnName("comment_count");
            ConfigureRunReference(entity);

            entity.HasOne(e => e.Video)
                .WithMany()
                .HasForeignKey(e => e.VideoId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => e.SnapshotDate);
        });

        // VideoStatusHistory
        modelBuilder.Entity<VideoStatusHistory>(entity =>
        {
            entity.ToTable("video_status_history");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.VideoId).HasColumnName("video_id").HasMaxLength(20);
            entity.Property(e => e.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.RecordedDate).HasColumnName("recorded_date");
            ConfigureRunReference(entity);

            entity.HasOne(e => e.Video)
                .WithMany()
                .HasForeignKey(e => e.VideoId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => e.VideoId);
        });

        // Channel
        modelBuilder.Entity<Channel>(entity =>
        {
            entity.ToTable("channels");
            entity.HasKey(e => e.ChannelId);
            entity.Property(e => e.ChannelId).HasColumnName("channel_id").HasMaxLength(30);
            entity.Property(e => e.Title).HasColumnName("title");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.CustomUrl).HasColumnName("custom_url");
            entity.Property(e => e.PublishedAt).HasColumnName("published_at");
            entity.Property(e => e.SubscriberCount).HasColumnName("subscriber_count");
            entity.Property(e => e.HiddenSubscriberCount).HasColumnName("hidden_subscriber_count");
            entity.Property(e => e.ViewCount).HasColumnName("view_count");
            entity.Property(e => e.VideoCount).HasColumnName("video_count");
            entity.Property(e => e.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
        });

        // ChannelMetadataHistory
        modelBuilder.Entity<ChannelMetadataHistory>(entity =>
        {
            entity.ToTable("channel_metadata_history");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.ChannelId).HasColumnName("channel_id").HasMaxLength(30);
            entity.Property(e => e.Title).HasColumnName("title");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.CustomUrl).HasColumnName("custom_url");
            entity.Property(e => e.PublishedAt).HasColumnName("published_at");
            entity.Property(e => e.RecordedDate).HasColumnName("recorded_date");
            ConfigureRunReference(entity);

            entity.HasOne(e => e.Channel)
                .WithMany()
                .HasForeignKey(e => e.ChannelId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => e.ChannelId);
        });

        // ChannelStatsDaily
        modelBuilder.Entity<ChannelStatsDaily>(entity =>
        {
            entity.ToTable("channel_stats_daily");
            entity.HasKey(e => new { e.ChannelId, e.SnapshotDate });
            entity.Property(e => e.ChannelId).HasColumnName("channel_id").HasMaxLength(30);
            entity.Property(e => e.SnapshotDate).HasColumnName("snapshot_date");
            entity.Property(e => e.SubscriberCount).HasColumnName("subscriber_count");
            entity.Property(e => e.ViewCount).HasColumnName("view_count");
            entity.Property(e => e.VideoCount).HasColumnName("video_count");
            ConfigureRunReference(entity);

            entity.HasOne(e => e.Channel)
                .WithMany()
                .HasForeignKey(e => e.ChannelId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => e.SnapshotDate);
        });

        // ChannelStatusHistory
        modelBuilder.Entity<ChannelStatusHistory>(entity =>
        {
            entity.ToTable("channel_status_history");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.ChannelId).HasColumnName("channel_id").HasMaxLength(30);
            entity.Property(e => e.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.RecordedDate).HasColumnName("recorded_date");
            ConfigureRunReference(entity);

            entity.HasOne(e => e.Channel)
                .WithMany()
                .HasForeignKey(e => e.ChannelId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => e.ChannelId);
        });
    }

    // videos와 video_metadata_history가 공유하는 확장 정적 필드
    private static void ConfigureVideoExtendedMetadata<T>(EntityTypeBuilder<T> entity) where T : class
    {
        entity.Property<string?>("PrivacyStatus").HasColumnName("privacy_status").HasMaxLength(20);
        entity.Property<bool?>("Embeddable").HasColumnName("embeddable");
        entity.Property<bool?>("MadeForKids").HasColumnName("made_for_kids");
        entity.Property<string?>("RegionAllowed").HasColumnName("region_allowed");
        entity.Property<string?>("RegionBlocked").HasColumnName("region_blocked");
        entity.Property<bool?>("IsAgeRestricted").HasColumnName("is_age_restricted");
        entity.Property<DateTime?>("ScheduledStartAt").HasColumnName("scheduled_start_at");
        entity.Property<DateTime?>("ActualStartAt").HasColumnName("actual_start_at");
        entity.Property<DateTime?>("ActualEndAt").HasColumnName("actual_end_at");
    }

    // run은 이력·통계의 출처 기록이므로 run이 참조되는 동안 삭제할 수 없다.
    private static void ConfigureRunReference<T>(EntityTypeBuilder<T> entity) where T : class
    {
        entity.Property<int>("RunId").HasColumnName("run_id");
        entity.HasOne<CollectionRun>()
            .WithMany()
            .HasForeignKey("RunId")
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex("RunId");
    }
}
