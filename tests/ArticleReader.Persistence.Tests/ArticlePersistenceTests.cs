using ArticleReader.Domain.Articles;
using ArticleReader.Persistence.Articles;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ArticleReader.Persistence.Tests;

public sealed class ArticlePersistenceTests
{
    [Fact]
    public async Task Migration_persists_article_and_extraction_history_with_unique_url()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ArticleDbContext>().UseSqlite(connection).Options;

        await using (var db = new ArticleDbContext(options))
        {
            await db.Database.MigrateAsync();
            var article = Article.Create("https://example.com/story");
            var attempt = article.BeginExtraction();
            article.CompleteExtraction(attempt, new ArticleExtractionData("Title", "Author", null, null,
                "A complete article body.", null, "test", []));
            db.Articles.Add(article);
            await db.SaveChangesAsync();
        }

        await using (var db = new ArticleDbContext(options))
        {
            var article = await db.Articles.Include(value => value.ExtractionAttempts).SingleAsync();
            article.Title.Should().Be("Title");
            article.ExtractionAttempts.Should().ContainSingle();
            article.ExtractionStatus.Should().Be(ExtractionStatus.Succeeded);
            article.ContentFormat.Should().Be("PlainText");

            db.Articles.Add(Article.Create("https://example.com/story#different-fragment"));
            var action = () => db.SaveChangesAsync();
            await action.Should().ThrowAsync<DbUpdateException>();
        }
    }
}
