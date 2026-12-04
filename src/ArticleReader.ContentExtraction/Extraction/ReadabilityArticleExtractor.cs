using ArticleReader.Application.Articles;
using SmartReader;

namespace ArticleReader.ContentExtraction.Extraction;

/// <summary>
/// Applies Mozilla Readability's article heuristics to HTML already retrieved by Article Reader.
/// This provider never performs network requests itself.
/// </summary>
public sealed class ReadabilityArticleExtractor : IArticleExtractionProvider
{
    public string Name => "mozilla-readability";
    public int Priority => 250;

    public bool CanHandle(string contentType, string body) =>
        contentType.Contains("html", StringComparison.OrdinalIgnoreCase)
        || body.Contains("<html", StringComparison.OrdinalIgnoreCase)
        || body.Contains("<body", StringComparison.OrdinalIgnoreCase);

    public ArticleExtractionResult? Extract(string body, Uri sourceUri)
    {
        var article = Reader.ParseArticle(sourceUri.AbsoluteUri, body);
        var content = ArticleMarkupSanitizer.Sanitize(article.Content, sourceUri);
        if (!article.IsReadable || string.IsNullOrWhiteSpace(HtmlContent.Normalize(article.TextContent)))
            return null;

        DateTimeOffset? publishedAt = article.PublicationDate is { } date
            ? new DateTimeOffset(DateTime.SpecifyKind(date, DateTimeKind.Utc))
            : null;
        var image = Uri.TryCreate(sourceUri, article.FeaturedImage, out var imageUri)
            ? imageUri.AbsoluteUri
            : null;

        return new ArticleExtractionResult(
            true,
            article.Title,
            article.Author,
            article.Excerpt,
            publishedAt,
            content,
            image,
            sourceUri.Host,
            Name,
            [],
            null,
            false,
            "SanitizedHtml");
    }
}
