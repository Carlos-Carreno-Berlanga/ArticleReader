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
        result.FeaturedImageUrl.Should().Be("https://news.example/images/cover.jpg");
        result.MainContent.Should().Contain("publicly available information");
        result.MainContent.Should().NotContain("Navigation should be removed");
        result.MainContent.Should().Contain("<h2>").And.Contain("<ol>").And.Contain("<blockquote>");
        result.MainContent.Should().Contain("href=\"https://news.example/reference\"");
        result.MainContent.Should().Contain("src=\"https://news.example/images/report.jpg\"")
            .And.Contain("alt=\"A reporter speaking at a public event\"");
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
    public async Task Engine_returns_ranked_image_metadata_and_selects_semantic_hero()
    {
        const string html = "<html><head><title>Images</title><meta property='og:image' content='/cover.jpg'><meta property='og:image:width' content='2500'><meta property='og:image:height' content='1667'></head><body><article><p>This article has enough publicly readable content to satisfy the extraction platform minimum quality checks and return metadata with contextual paragraphs that make the sample a complete readable article for this test case.</p><img src='/cover.jpg' alt='Cover photograph'><img src='/pixel.gif' width='1' height='1'></article></body></html>";
        var engine = new ArticleExtractionEngine(new TestFetcher(html), [new GenericHtmlArticleExtractor()], [], NullLogger<ArticleExtractionEngine>.Instance);

        var result = await engine.ExtractAsync(Source.AbsoluteUri, CancellationToken.None);

        result.Images.Should().ContainSingle();
        result.Images![0].Url.Should().Be("https://news.example/cover.jpg");
        result.Images[0].IsHeroImage.Should().BeTrue();
        result.Images[0].Width.Should().Be(2500);
        result.Images[0].Height.Should().Be(1667);
        result.Images[0].Score.Should().BeGreaterThan(80);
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
        var sanitized = ArticleMarkupSanitizer.Sanitize("<p onclick='x'>Safe <svg><text>bad</text></svg> text <code>inline</code><sup>2</sup><del>removed</del><a href='javascript:alert(1)'>unsafe link</a><a href='/ok' style='color:red'>ok</a></p><pre style='color:red'><code>sample()</code></pre><hr style='border:0'><script>bad()</script><style>.reader-content{display:none}</style>", Source);

        sanitized.Should().Contain("Safe").And.Contain("unsafe link");
        sanitized.Should().Contain("href=\"https://news.example/ok\"").And.Contain("target=\"_blank\"");
        sanitized.Should().Contain("<code>").And.Contain("<sup>").And.Contain("<del>").And.Contain("<pre>").And.Contain("<hr>");
        sanitized.Should().NotContain("onclick").And.NotContain("javascript:").And.NotContain("<svg").And.NotContain("<script").And.NotContain("<style").And.NotContain("style=").And.NotContain("color:red");
    }

    [Fact]
    public void Sanitizer_keeps_article_images_as_safe_urls_and_discards_tracking_images()
    {
        var sanitized = ArticleMarkupSanitizer.Sanitize("<p>Text <img data-srcset='../images/story.jpg 800w, ../images/story-small.jpg 400w' src='data:image/gif;base64,abc' alt='A useful scene' width='800' style='float:right' onerror='bad()'><picture><source srcset='/images/picture.jpg 800w'><img alt='A picture fallback'></picture><noscript><img src='/images/fallback.jpg' alt='A no-script fallback'></noscript><img src='/pixel.gif' width='1' height='1' alt=''><img src='javascript:alert(1)' alt='unsafe'></p>", Source);

        sanitized.Should().Contain("src=\"https://news.example/images/story.jpg\"")
            .And.Contain("alt=\"A useful scene\"")
            .And.Contain("referrerpolicy=\"no-referrer\"");
        sanitized.Should().Contain("src=\"https://news.example/images/picture.jpg\"")
            .And.Contain("src=\"https://news.example/images/fallback.jpg\"");
        sanitized.Should().NotContain("data:image").And.NotContain("pixel.gif").And.NotContain("javascript:")
            .And.NotContain("onerror").And.NotContain("style=").And.NotContain("width=");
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
