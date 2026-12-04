using ArticleReader.Application.Articles;
using ArticleReader.ContentExtraction.Extraction;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace ArticleReader.ContentExtraction.Tests;

public sealed class ArticleExtractionTests
{
    private static readonly Uri Source = new("https://news.example/story");

    [Fact]
    public void JsonLd_extracts_news_article_metadata_and_body()
    {
        var result = new JsonLdArticleExtractor().Extract(Fixture("article-jsonld.html"), Source);

        result.Should().NotBeNull();
        result!.Title.Should().Be("Structured News");
        result.Author.Should().Be("Ada Reporter");
        result.MainContent.Should().Contain("public article text");
    }

    [Fact]
    public void Generic_extractor_handles_semantic_article_without_jsonld()
    {
        var result = new GenericHtmlArticleExtractor().Extract(Fixture("article-semantic.html"), Source);

        result.Should().NotBeNull();
        result!.Success.Should().BeTrue();
        result.ContentFormat.Should().Be("SanitizedHtml");
        result.Author.Should().Be("Sam Writer");
        result.MainContent.Should().Contain("publicly available information");
        result.MainContent.Should().NotContain("Navigation should be removed");
        result.MainContent.Should().Contain("<h2>").And.Contain("<ol>").And.Contain("<blockquote>");
        result.MainContent.Should().Contain("href=\"https://news.example/reference\"");
    }

    [Fact]
    public void Malformed_jsonld_does_not_throw()
    {
        var result = new JsonLdArticleExtractor().Extract("<script type='application/ld+json'>{bad</script>", Source);

        result.Should().NotBeNull();
        result!.Success.Should().BeFalse();
        result.Warnings.Should().ContainSingle();
    }

    [Fact]
    public void Empty_page_is_not_claimed_as_success()
    {
        var result = new GenericHtmlArticleExtractor().Extract("<html><body><p></p></body></html>", Source);

        result.Should().NotBeNull();
        result!.Success.Should().BeFalse();
    }

    [Fact]
    public void OpenGraph_metadata_is_extracted_with_article_text()
    {
        const string html = "<html><head><meta property='og:title' content='Open Graph Story'><meta property='og:description' content='A short summary.'><meta property='og:image' content='/image.jpg'></head><body><article><p>This is a publicly available article with enough words to validate metadata extraction and the readable text body for the reader.</p><p>A second sentence adds context to this sample page.</p></article></body></html>";

        var result = new OpenGraphArticleExtractor().Extract(html, Source);

        result.Should().NotBeNull();
        result!.Title.Should().Be("Open Graph Story");
        result.FeaturedImageUrl.Should().Be("https://news.example/image.jpg");
        result.MainContent.Should().Contain("publicly available article");
    }

    [Fact]
    public void Rss_provider_extracts_feed_item_content()
    {
        var result = new RssArticleExtractor().Extract(Fixture("article-rss.xml"), Source);

        result.Should().NotBeNull();
        result!.Title.Should().Be("Feed article");
        result.Author.Should().Be("Feed Author");
        result.MainContent.Should().Contain("realistic stored fixture");
    }

    [Fact]
    public void Sanitizer_removes_unsafe_markup_and_links()
    {
        var sanitized = ArticleMarkupSanitizer.Sanitize("<p onclick='x'>Safe <img src=x> text <code>inline</code><sup>2</sup><del>removed</del><a href='javascript:alert(1)'>unsafe link</a><a href='/ok' style='color:red'>ok</a></p><pre style='color:red'><code>sample()</code></pre><hr style='border:0'><script>bad()</script><style>.reader-content{display:none}</style>", Source);

        sanitized.Should().Contain("Safe").And.Contain("unsafe link");
        sanitized.Should().Contain("href=\"https://news.example/ok\"").And.Contain("target=\"_blank\"");
        sanitized.Should().Contain("<code>").And.Contain("<sup>").And.Contain("<del>").And.Contain("<pre>").And.Contain("<hr>");
        sanitized.Should().NotContain("onclick").And.NotContain("javascript:").And.NotContain("<img").And.NotContain("<script").And.NotContain("<style").And.NotContain("style=").And.NotContain("color:red");
    }

    [Fact]
    public async Task Engine_uses_structured_provider_before_generic_provider()
    {
        var providers = new IArticleExtractionProvider[]
        {
            new GenericHtmlArticleExtractor(), new JsonLdArticleExtractor(), new OpenGraphArticleExtractor()
        };
        var engine = new ArticleExtractionEngine(new TestFetcher(Fixture("article-jsonld.html")), providers, [], NullLogger<ArticleExtractionEngine>.Instance);

        var result = await engine.ExtractAsync(Source.AbsoluteUri, CancellationToken.None);

        result.Success.Should().BeTrue();
        result.ExtractionMethod.Should().Be("json-ld");
    }

    [Fact]
    public async Task Engine_falls_back_when_structured_content_is_suspiciously_short()
    {
        const string html = "<html><head><script type='application/ld+json'>{\"@type\":\"Article\",\"headline\":\"Teaser\",\"articleBody\":\"A tiny teaser.\"}</script></head><body><article><h1>Full Article</h1><p>This longer semantic article body is available to every visitor and provides sufficient useful content to meet the extraction quality threshold for the reading experience.</p><p>The provider fallback should reach this body after rejecting the short structured teaser text.</p></article></body></html>";
        var engine = new ArticleExtractionEngine(new TestFetcher(html),
            [new JsonLdArticleExtractor(), new GenericHtmlArticleExtractor()], [], NullLogger<ArticleExtractionEngine>.Instance);

        var result = await engine.ExtractAsync(Source.AbsoluteUri, CancellationToken.None);

        result.Success.Should().BeTrue();
        result.ExtractionMethod.Should().Be("generic-html");
        result.Warnings.Should().Contain(warning => warning.Contains("unusually short", StringComparison.OrdinalIgnoreCase));
    }

    private static string Fixture(string fileName) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName));

    private sealed class TestFetcher(string body) : IArticleFetcher
    {
        public Task<ArticleFetchResult> FetchAsync(Uri uri, CancellationToken cancellationToken) =>
            Task.FromResult(new ArticleFetchResult(uri, "text/html", body));
    }
}
