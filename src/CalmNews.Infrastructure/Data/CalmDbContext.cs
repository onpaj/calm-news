using CalmNews.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CalmNews.Infrastructure.Data;

public class CalmDbContext(DbContextOptions<CalmDbContext> options) : DbContext(options)
{
    public const int Dimensions = 512;

    public DbSet<Source> Sources => Set<Source>();
    public DbSet<ArticleEntity> Articles => Set<ArticleEntity>();
    public DbSet<ArticleScore> ArticleScores => Set<ArticleScore>();
    public DbSet<ArticleKeyword> ArticleKeywords => Set<ArticleKeyword>();
    public DbSet<Cluster> Clusters => Set<Cluster>();
    public DbSet<ClusterReview> ClusterReviews => Set<ClusterReview>();
    public DbSet<Profile> Profiles => Set<Profile>();
    public DbSet<Invite> Invites => Set<Invite>();
    public DbSet<EventRead> EventReads => Set<EventRead>();
    public DbSet<Digest> Digests => Set<Digest>();
    public DbSet<TopicPreference> TopicPreferences => Set<TopicPreference>();
    public DbSet<LlmUsageEntity> LlmUsage => Set<LlmUsageEntity>();

    public static void Configure(DbContextOptionsBuilder options, string connectionString) => options
        .UseNpgsql(connectionString, npgsql => npgsql.UseVector())
        .UseSnakeCaseNamingConvention();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.HasPostgresExtension("vector");
        model.Entity<Source>().HasIndex(s => s.FeedUrl).IsUnique();

        model.Entity<ArticleEntity>(article =>
        {
            article.ToTable("articles");
            article.Property(a => a.Embedding).HasColumnType($"vector({Dimensions})");
            article.Property(a => a.Status).HasConversion<string>();
            article.HasIndex(a => a.UrlCanonical).IsUnique();
            article.HasIndex(a => new { a.SourceId, a.ContentHash }).IsUnique();
            article.HasIndex(a => a.Status);
            article.HasIndex(a => a.PublishedAt);
            // No HNSW index on purpose. Neighbours are searched within a few days only, which is a few thousand rows,
            // and an approximate index filtered by date can miss the nearest article and so split an event.
            article.HasOne(a => a.Cluster).WithMany(c => c.Articles).HasForeignKey(a => a.ClusterId).OnDelete(DeleteBehavior.SetNull);
            article.HasOne(a => a.Score).WithOne().HasForeignKey<ArticleScore>(s => s.ArticleId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<ArticleScore>(score =>
        {
            score.HasKey(s => s.ArticleId);
            Json(score.Property(s => s.Value));
        });

        model.Entity<ArticleKeyword>(keyword =>
        {
            keyword.HasKey(k => new { k.ArticleId, k.Keyword });
            keyword.HasIndex(k => k.Keyword);
            keyword.Property(k => k.Kind).HasConversion<string>();
            keyword.HasOne<ArticleEntity>().WithMany().HasForeignKey(k => k.ArticleId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<Cluster>(cluster =>
        {
            cluster.Property(c => c.Centroid).HasColumnType($"vector({Dimensions})");
            cluster.Property(c => c.Verdict).HasConversion<string>();
            cluster.HasIndex(c => c.LastArticleAt);
            Json(cluster.Property(c => c.Categories));
        });

        model.Entity<ClusterReview>(review =>
        {
            Json(review.Property(r => r.Value));
            review.HasOne<Cluster>().WithMany(c => c.Reviews).HasForeignKey(r => r.ClusterId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<Profile>(profile =>
        {
            Json(profile.Property(p => p.Thresholds));
            profile.Property(p => p.AdminId).HasDefaultValueSql("gen_random_uuid()");
            profile.HasIndex(p => p.AdminId).IsUnique();
            profile.HasOne<Invite>().WithMany().HasForeignKey(p => p.InviteToken).OnDelete(DeleteBehavior.SetNull);
        });
        model.Entity<Invite>().HasKey(i => i.Token);
        model.Entity<EventRead>(read =>
        {
            read.ToTable("event_reads");
            read.HasKey(r => new { r.ProfileId, r.ClusterId });
            read.Property(r => r.Verdict).HasConversion<string>();
            read.HasOne<Profile>().WithMany().HasForeignKey(r => r.ProfileId).OnDelete(DeleteBehavior.Cascade);
            read.HasOne<Cluster>().WithMany().HasForeignKey(r => r.ClusterId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<Digest>().HasIndex(d => new { d.ProfileId, d.Date }).IsUnique();
        model.Entity<TopicPreference>(preference =>
        {
            preference.HasKey(p => new { p.ProfileId, p.Keyword });
            preference.HasOne<Profile>().WithMany().HasForeignKey(p => p.ProfileId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<LlmUsageEntity>(usage =>
        {
            usage.ToTable("llm_usage");
            usage.HasKey(u => new { u.Day, u.Stage, u.Model });
        });
    }

    private static void Json<T>(PropertyBuilder<T> property) where T : class => property
        .HasColumnType("jsonb")
        .HasConversion(
            new ValueConverter<T, string>(value => CoreJson.Serialize(value), json => CoreJson.Parse<T>(json)),
            new ValueComparer<T>(
                (a, b) => CoreJson.Serialize(a) == CoreJson.Serialize(b),
                value => CoreJson.Serialize(value).GetHashCode(),
                value => CoreJson.Parse<T>(CoreJson.Serialize(value))));
}
