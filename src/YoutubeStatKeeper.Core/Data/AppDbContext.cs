using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using YoutubeStatKeeper.Core.Models;

namespace YoutubeStatKeeper.Core.Data;

/// <summary>
/// 수집 run, 영상·채널과 그 이력·일일 통계를 담는 SQLite DB 컨텍스트입니다.
/// </summary>
/// <param name="options">DB 컨텍스트 옵션.</param>
public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    // 컬럼 길이
    private const int VideoIdMaxLength = 20;
    private const int ChannelIdMaxLength = 30;
    private const int EnumMaxLength = 20;

    /// <summary>
    /// 수집 run 테이블을 가져옵니다.
    /// </summary>
    public DbSet<CollectionRun> CollectionRuns => Set<CollectionRun>();

    /// <summary>
    /// 영상 테이블을 가져옵니다.
    /// </summary>
    public DbSet<Video> Videos => Set<Video>();

    /// <summary>
    /// 영상 메타데이터 이력 테이블을 가져옵니다.
    /// </summary>
    public DbSet<VideoMetadataHistory> VideoMetadataHistories => Set<VideoMetadataHistory>();

    /// <summary>
    /// 영상 일일 통계 테이블을 가져옵니다.
    /// </summary>
    public DbSet<VideoStatsDaily> VideoStatsDailies => Set<VideoStatsDaily>();

    /// <summary>
    /// 영상 상태 이력 테이블을 가져옵니다.
    /// </summary>
    public DbSet<VideoStatusHistory> VideoStatusHistories => Set<VideoStatusHistory>();

    /// <summary>
    /// 채널 테이블을 가져옵니다.
    /// </summary>
    public DbSet<Channel> Channels => Set<Channel>();

    /// <summary>
    /// 채널 메타데이터 이력 테이블을 가져옵니다.
    /// </summary>
    public DbSet<ChannelMetadataHistory> ChannelMetadataHistories => Set<ChannelMetadataHistory>();

    /// <summary>
    /// 채널 일일 통계 테이블을 가져옵니다.
    /// </summary>
    public DbSet<ChannelStatsDaily> ChannelStatsDailies => Set<ChannelStatsDaily>();

    /// <summary>
    /// 채널 상태 이력 테이블을 가져옵니다.
    /// </summary>
    public DbSet<ChannelStatusHistory> ChannelStatusHistories => Set<ChannelStatusHistory>();

    /// <summary>
    /// EF Core가 모델을 만들기 전에 호출하며, 여기서는 모든 DateTime 속성에 UTC 변환기를 겁니다.
    /// SQLite는 DateTime을 Kind 없이 저장하므로, 읽을 때 UTC로 지정합니다(직렬화 시 "Z" 표기).
    /// 이 앱은 모든 시각을 UTC로 저장합니다.
    /// </summary>
    /// <param name="configurationBuilder">규약 설정 빌더.</param>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<UtcDateTimeConverter>();
    }

    /// <summary>
    /// 저장한 값은 그대로 두고, 읽은 값의 Kind를 UTC로 지정하는 값 변환기입니다.
    /// </summary>
    private sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        v => v,
        v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    /// <summary>
    /// EF Core가 모델을 만들 때 호출하며, 여기서는 엔티티별 테이블·컬럼 이름과 키, 관계, 인덱스를 설정합니다.
    /// </summary>
    /// <param name="modelBuilder">모델 빌더.</param>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // 기본 설정을 먼저 적용합니다.
        base.OnModelCreating(modelBuilder);

        // 수집 run 테이블을 설정합니다.
        modelBuilder.Entity<CollectionRun>(entity =>
        {
            // 테이블과 컬럼을 매핑합니다.
            entity.ToTable("collection_runs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.SnapshotDate).HasColumnName("snapshot_date");
            entity.Property(e => e.Trigger).HasColumnName("trigger").HasConversion<string>().HasMaxLength(EnumMaxLength);
            entity.Property(e => e.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(EnumMaxLength);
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

            // 날짜별 상태 조회용 인덱스를 둡니다.
            entity.HasIndex(e => new { e.SnapshotDate, e.Status });

            // 실행 중인 run을 하나로 제한합니다(상주 서비스와 즉시 수집 CLI의 동시 쓰기를 막기 위해).
            entity.HasIndex(e => e.Status)
                .IsUnique()
                .HasFilter("\"status\" = 'Running'")
                .HasDatabaseName("UX_collection_runs_running");
        });

        // 영상 테이블을 설정합니다.
        modelBuilder.Entity<Video>(entity =>
        {
            // 테이블과 컬럼을 매핑합니다.
            entity.ToTable("videos");
            entity.HasKey(e => e.VideoId);
            entity.Property(e => e.VideoId).HasColumnName("video_id").HasMaxLength(VideoIdMaxLength);
            entity.ComplexProperty(e => e.Metadata, ConfigureVideoMetadata);
            entity.Property(e => e.ViewCount).HasColumnName("view_count");
            entity.Property(e => e.LikeCount).HasColumnName("like_count");
            entity.Property(e => e.CommentCount).HasColumnName("comment_count");
            entity.Property(e => e.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(EnumMaxLength);
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
        });

        // 영상 메타데이터 이력 테이블을 설정합니다.
        modelBuilder.Entity<VideoMetadataHistory>(entity =>
        {
            // 테이블과 컬럼을 매핑합니다.
            entity.ToTable("video_metadata_history");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.VideoId).HasColumnName("video_id").HasMaxLength(VideoIdMaxLength);
            entity.ComplexProperty(e => e.Metadata, ConfigureVideoMetadata);
            entity.Property(e => e.RecordedDate).HasColumnName("recorded_date");
            ConfigureRunReference(entity);

            // 영상이 지워지면 함께 지웁니다.
            entity.HasOne(e => e.Video)
                .WithMany()
                .HasForeignKey(e => e.VideoId)
                .OnDelete(DeleteBehavior.Cascade);

            // 영상별 조회용 인덱스를 둡니다.
            entity.HasIndex(e => e.VideoId);
        });

        // 영상 일일 통계 테이블을 설정합니다.
        modelBuilder.Entity<VideoStatsDaily>(entity =>
        {
            // 테이블과 컬럼을 매핑합니다.
            entity.ToTable("video_stats_daily");
            entity.HasKey(e => new { e.VideoId, e.SnapshotDate });
            entity.Property(e => e.VideoId).HasColumnName("video_id").HasMaxLength(VideoIdMaxLength);
            entity.Property(e => e.SnapshotDate).HasColumnName("snapshot_date");
            entity.Property(e => e.ViewCount).HasColumnName("view_count");
            entity.Property(e => e.LikeCount).HasColumnName("like_count");
            entity.Property(e => e.CommentCount).HasColumnName("comment_count");
            ConfigureRunReference(entity);

            // 영상이 지워지면 함께 지웁니다.
            entity.HasOne(e => e.Video)
                .WithMany()
                .HasForeignKey(e => e.VideoId)
                .OnDelete(DeleteBehavior.Cascade);

            // 날짜별 조회용 인덱스를 둡니다.
            entity.HasIndex(e => e.SnapshotDate);
        });

        // 영상 상태 이력 테이블을 설정합니다.
        modelBuilder.Entity<VideoStatusHistory>(entity =>
        {
            // 테이블과 컬럼을 매핑합니다.
            entity.ToTable("video_status_history");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.VideoId).HasColumnName("video_id").HasMaxLength(VideoIdMaxLength);
            entity.Property(e => e.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(EnumMaxLength);
            entity.Property(e => e.RecordedDate).HasColumnName("recorded_date");
            ConfigureRunReference(entity);

            // 영상이 지워지면 함께 지웁니다.
            entity.HasOne(e => e.Video)
                .WithMany()
                .HasForeignKey(e => e.VideoId)
                .OnDelete(DeleteBehavior.Cascade);

            // 영상별 조회용 인덱스를 둡니다.
            entity.HasIndex(e => e.VideoId);
        });

        // 채널 테이블을 설정합니다.
        modelBuilder.Entity<Channel>(entity =>
        {
            // 테이블과 컬럼을 매핑합니다.
            entity.ToTable("channels");
            entity.HasKey(e => e.ChannelId);
            entity.Property(e => e.ChannelId).HasColumnName("channel_id").HasMaxLength(ChannelIdMaxLength);
            entity.ComplexProperty(e => e.Metadata, ConfigureChannelMetadata);
            entity.Property(e => e.SubscriberCount).HasColumnName("subscriber_count");
            entity.Property(e => e.HiddenSubscriberCount).HasColumnName("hidden_subscriber_count");
            entity.Property(e => e.ViewCount).HasColumnName("view_count");
            entity.Property(e => e.VideoCount).HasColumnName("video_count");
            entity.Property(e => e.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(EnumMaxLength);
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
        });

        // 채널 메타데이터 이력 테이블을 설정합니다.
        modelBuilder.Entity<ChannelMetadataHistory>(entity =>
        {
            // 테이블과 컬럼을 매핑합니다.
            entity.ToTable("channel_metadata_history");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.ChannelId).HasColumnName("channel_id").HasMaxLength(ChannelIdMaxLength);
            entity.ComplexProperty(e => e.Metadata, ConfigureChannelMetadata);
            entity.Property(e => e.RecordedDate).HasColumnName("recorded_date");
            ConfigureRunReference(entity);

            // 채널이 지워지면 함께 지웁니다.
            entity.HasOne(e => e.Channel)
                .WithMany()
                .HasForeignKey(e => e.ChannelId)
                .OnDelete(DeleteBehavior.Cascade);

            // 채널별 조회용 인덱스를 둡니다.
            entity.HasIndex(e => e.ChannelId);
        });

        // 채널 일일 통계 테이블을 설정합니다.
        modelBuilder.Entity<ChannelStatsDaily>(entity =>
        {
            // 테이블과 컬럼을 매핑합니다.
            entity.ToTable("channel_stats_daily");
            entity.HasKey(e => new { e.ChannelId, e.SnapshotDate });
            entity.Property(e => e.ChannelId).HasColumnName("channel_id").HasMaxLength(ChannelIdMaxLength);
            entity.Property(e => e.SnapshotDate).HasColumnName("snapshot_date");
            entity.Property(e => e.SubscriberCount).HasColumnName("subscriber_count");
            entity.Property(e => e.ViewCount).HasColumnName("view_count");
            entity.Property(e => e.VideoCount).HasColumnName("video_count");
            ConfigureRunReference(entity);

            // 채널이 지워지면 함께 지웁니다.
            entity.HasOne(e => e.Channel)
                .WithMany()
                .HasForeignKey(e => e.ChannelId)
                .OnDelete(DeleteBehavior.Cascade);

            // 날짜별 조회용 인덱스를 둡니다.
            entity.HasIndex(e => e.SnapshotDate);
        });

        // 채널 상태 이력 테이블을 설정합니다.
        modelBuilder.Entity<ChannelStatusHistory>(entity =>
        {
            // 테이블과 컬럼을 매핑합니다.
            entity.ToTable("channel_status_history");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.ChannelId).HasColumnName("channel_id").HasMaxLength(ChannelIdMaxLength);
            entity.Property(e => e.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(EnumMaxLength);
            entity.Property(e => e.RecordedDate).HasColumnName("recorded_date");
            ConfigureRunReference(entity);

            // 채널이 지워지면 함께 지웁니다.
            entity.HasOne(e => e.Channel)
                .WithMany()
                .HasForeignKey(e => e.ChannelId)
                .OnDelete(DeleteBehavior.Cascade);

            // 채널별 조회용 인덱스를 둡니다.
            entity.HasIndex(e => e.ChannelId);
        });
    }

    /// <summary>
    /// 영상 메타데이터의 컬럼을 매핑합니다. videos와 video_metadata_history가 같은 컬럼 구성을 씁니다.
    /// </summary>
    /// <param name="metadata">영상 메타데이터 복합 속성 빌더.</param>
    private static void ConfigureVideoMetadata(ComplexPropertyBuilder<VideoMetadata> metadata)
    {
        metadata.Property(m => m.Title).HasColumnName("title");
        metadata.Property(m => m.ChannelId).HasColumnName("channel_id").HasMaxLength(ChannelIdMaxLength);
        metadata.Property(m => m.ChannelTitle).HasColumnName("channel_title");
        metadata.Property(m => m.PublishedAt).HasColumnName("published_at");
        metadata.Property(m => m.DurationSeconds).HasColumnName("duration");
        metadata.Property(m => m.Tags).HasColumnName("tags");
        metadata.Property(m => m.Description).HasColumnName("description");
        metadata.Property(m => m.CategoryId).HasColumnName("category_id");
        metadata.Property(m => m.PrivacyStatus).HasColumnName("privacy_status").HasMaxLength(EnumMaxLength);
        metadata.Property(m => m.Embeddable).HasColumnName("embeddable");
        metadata.Property(m => m.MadeForKids).HasColumnName("made_for_kids");
        metadata.Property(m => m.RegionAllowed).HasColumnName("region_allowed");
        metadata.Property(m => m.RegionBlocked).HasColumnName("region_blocked");
        metadata.Property(m => m.IsAgeRestricted).HasColumnName("is_age_restricted");
        metadata.Property(m => m.ScheduledStartAt).HasColumnName("scheduled_start_at");
        metadata.Property(m => m.ActualStartAt).HasColumnName("actual_start_at");
        metadata.Property(m => m.ActualEndAt).HasColumnName("actual_end_at");
    }

    /// <summary>
    /// 채널 메타데이터의 컬럼을 매핑합니다. channels와 channel_metadata_history가 같은 컬럼 구성을 씁니다.
    /// </summary>
    /// <param name="metadata">채널 메타데이터 복합 속성 빌더.</param>
    private static void ConfigureChannelMetadata(ComplexPropertyBuilder<ChannelMetadata> metadata)
    {
        metadata.Property(m => m.Title).HasColumnName("title");
        metadata.Property(m => m.Description).HasColumnName("description");
        metadata.Property(m => m.CustomUrl).HasColumnName("custom_url");
        metadata.Property(m => m.PublishedAt).HasColumnName("published_at");
    }

    /// <summary>
    /// 이력·통계 행이 출처 run을 가리키는 외래 키를 설정합니다.
    /// run은 이력·통계의 출처 기록이므로 run이 참조되는 동안 삭제할 수 없습니다.
    /// </summary>
    /// <typeparam name="T">run을 참조하는 엔티티 형식.</typeparam>
    /// <param name="entity">엔티티 형식 빌더.</param>
    private static void ConfigureRunReference<T>(EntityTypeBuilder<T> entity) where T : class
    {
        // run ID 컬럼과 삭제 제한 외래 키를 둡니다.
        entity.Property<int>("RunId").HasColumnName("run_id");
        entity.HasOne<CollectionRun>()
            .WithMany()
            .HasForeignKey("RunId")
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex("RunId");
    }
}
