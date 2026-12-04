using ArticleReader.Domain.Articles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArticleReader.Persistence.Articles;

public sealed class ExtractionAttemptConfiguration : IEntityTypeConfiguration<ExtractionAttempt>
{
    public void Configure(EntityTypeBuilder<ExtractionAttempt> builder)
    {
        builder.ToTable("ExtractionAttempts");
        builder.HasKey(attempt => attempt.Id);
        builder.Property(attempt => attempt.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(attempt => attempt.ExtractionMethod).HasMaxLength(100);
        builder.Property(attempt => attempt.Error).HasMaxLength(1000);
        builder.Property(attempt => attempt.Warnings);
        builder.Property(attempt => attempt.StartedAt).IsRequired();
        builder.Property(attempt => attempt.CompletedAt).IsRequired(false);
        builder.HasIndex(attempt => new { attempt.ArticleId, attempt.StartedAt });
    }
}
