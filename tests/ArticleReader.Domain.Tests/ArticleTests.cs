using ArticleReader.Domain.Articles;
using FluentAssertions;

namespace ArticleReader.Domain.Tests;

public sealed class ArticleTests
{
    [Fact]
    public void Create_normalizes_url_and_starts_pending()
    {
        var article = Article.Create("HTTPS://Example.COM/story/?utm_source=x#comments");

        article.NormalizedUrl.Should().Be("https://example.com/story?utm_source=x");
        article.SourceDomain.Should().Be("example.com");
        article.ExtractionStatus.Should().Be(ExtractionStatus.Pending);
        article.Id.Should().NotBeEmpty();
    }

    [Theory]
    [InlineData("file:///etc/passwd")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://user:password@example.com/story")]
    [InlineData("not a url")]
    public void Create_rejects_invalid_or_unsafe_urls(string url)
    {
        var action = () => Article.Create(url);

        action.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Extraction_attempt_transitions_to_success()
    {
        var article = Article.Create("https://example.com/story");
        var attempt = article.BeginExtraction();

        article.ExtractionStatus.Should().Be(ExtractionStatus.Extracting);
        article.CompleteExtraction(attempt, new ArticleExtractionData(
            "A title", "An author", null, null, "Readable text.", null, "json-ld", []));

        article.ExtractionStatus.Should().Be(ExtractionStatus.Succeeded);
        article.Title.Should().Be("A title");
        article.ExtractedContent.Should().Be("Readable text.");
        article.ExtractionAttempts.Should().ContainSingle().Which.Status.Should().Be(ExtractionStatus.Succeeded);
    }

    [Fact]
    public void Cannot_start_two_extractions_at_once()
    {
        var article = Article.Create("https://example.com/story");
        article.BeginExtraction();

        var action = () => article.BeginExtraction();

        action.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Cannot_complete_an_attempt_owned_by_another_article()
    {
        var article = Article.Create("https://example.com/one");
        var other = Article.Create("https://example.com/two");
        var attempt = other.BeginExtraction();

        var action = () => article.CompleteExtraction(attempt, new ArticleExtractionData(
            "A title", null, null, null, "Readable text.", null, "html", []));

        action.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Failed_extraction_can_be_retried_and_history_is_kept()
    {
        var article = Article.Create("https://example.com/story");
        var first = article.BeginExtraction();
        article.FailExtraction(first, "Page unavailable", unavailable: true);

        var retry = article.BeginExtraction();

        article.ExtractionStatus.Should().Be(ExtractionStatus.Extracting);
        article.ExtractionAttempts.Should().HaveCount(2);
        retry.Status.Should().Be(ExtractionStatus.Extracting);
    }
}
