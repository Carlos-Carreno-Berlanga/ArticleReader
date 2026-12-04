using ArticleReader.Domain.Articles;
using Microsoft.EntityFrameworkCore;

namespace ArticleReader.Persistence.Articles;

public sealed class ArticleDbContext(DbContextOptions<ArticleDbContext> options) : DbContext(options), ArticleReader.Application.Articles.IUnitOfWork
{
    public DbSet<Article> Articles => Set<Article>();
    public DbSet<ExtractionAttempt> ExtractionAttempts => Set<ExtractionAttempt>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new ArticleConfiguration());
        modelBuilder.ApplyConfiguration(new ExtractionAttemptConfiguration());
        base.OnModelCreating(modelBuilder);
    }
}
