using ArticleReader.Domain.Articles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArticleReader.Persistence.Articles;

public sealed class ArticleConfiguration : IEntityTypeConfiguration<Article>
{
    public void Configure(EntityTypeBuilder<Article> builder)
    {
        builder.ToTable("Articles");
        builder.HasKey(article => article.Id);
        builder.Property(article => article.OriginalUrl).HasMaxLength(2048).IsRequired();
        builder.Property(article => article.NormalizedUrl).HasMaxLength(2048).IsRequired();
        builder.HasIndex(article => article.NormalizedUrl).IsUnique();
        builder.Property(article => article.Title).HasMaxLength(512).IsRequired();
        builder.Property(article => article.Author).HasMaxLength(256);
        builder.Property(article => article.Description).HasMaxLength(2000);
        builder.Property(article => article.PublishedAt).IsRequired(false);
        builder.Property(article => article.ExtractedContent).IsRequired(false);
        builder.Property(article => article.ContentFormat).HasMaxLength(32).HasDefaultValue("PlainText").IsRequired();
        builder.Property(article => article.FeaturedImageUrl).HasMaxLength(2048);
        builder.Property(article => article.SourceDomain).HasMaxLength(253).IsRequired();
        builder.Property(article => article.ExtractionStatus).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(article => article.ExtractionError).HasMaxLength(1000);
        builder.Property(article => article.CreatedAt)
            .HasConversion(value => value.UtcDateTime, value => new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc)))
            .IsRequired();
        builder.Property(article => article.UpdatedAt)
            .HasConversion(value => value.UtcDateTime, value => new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc)))
            .IsRequired();
        builder.HasIndex(article => article.CreatedAt);
        builder.HasMany(article => article.ExtractionAttempts)
            .WithOne()
            .HasForeignKey(attempt => attempt.ArticleId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(article => article.ExtractionAttempts).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
