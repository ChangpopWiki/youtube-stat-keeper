using Microsoft.EntityFrameworkCore;
using YoutubeStatKeeper.Core.Models;

namespace YoutubeStatKeeper.Core.Data;

public class AppDbContext : DbContext
{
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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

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
            entity.Property(e => e.ViewCount).HasColumnName("view_count");
            entity.Property(e => e.LikeCount).HasColumnName("like_count");
            entity.Property(e => e.CommentCount).HasColumnName("comment_count");
            entity.Property(e => e.IsAvailable).HasColumnName("is_available").HasDefaultValue(true);
            entity.Property(e => e.IsTracked).HasColumnName("is_tracked").HasDefaultValue(true);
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
            entity.Property(e => e.RecordedDate).HasColumnName("recorded_date");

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
            entity.Property(e => e.ViewCount).HasColumnName("view_count");
            entity.Property(e => e.VideoCount).HasColumnName("video_count");
            entity.Property(e => e.IsAvailable).HasColumnName("is_available").HasDefaultValue(true);
            entity.Property(e => e.IsTracked).HasColumnName("is_tracked").HasDefaultValue(true);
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

            entity.HasOne(e => e.Channel)
                .WithMany()
                .HasForeignKey(e => e.ChannelId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => e.ChannelId);
        });
    }
}
