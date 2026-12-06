using AngleSharp.Html.Parser;
using ArticleReader.Application.Articles;

namespace ArticleReader.ContentExtraction.Extraction;

public sealed class GenericHtmlArticleExtractor : IArticleExtractionProvider
{
    public string Name => "generic-html";
    public int Priority => 300;
    public bool CanHandle(string contentType, string body) =>
        contentType.Contains("html", StringComparison.OrdinalIgnoreCase) || body.Contains("<html", StringComparison.OrdinalIgnoreCase);

    public ArticleExtractionResult? Extract(string body, Uri sourceUri)
    {
        var document = new HtmlParser().ParseDocument(body);
        var content = HtmlContent.ExtractMarkup(body, sourceUri);
        return new ArticleExtractionResult(
            !string.IsNullOrWhiteSpace(HtmlContent.Extract(body)),
            document.QuerySelector("h1")?.TextContent.Trim() ?? document.Title,
            HtmlContent.Meta(document, "author") ?? document.QuerySelector("[rel='author']")?.TextContent.Trim(),
            HtmlContent.Meta(document, "description"),
            HtmlContent.ParseDate(HtmlContent.Meta(document, "article:published_time", "article:published_time") ?? HtmlContent.Meta(document, "date")),
            content,
            ArticleMarkupSanitizer.ResolveSafeUrl(HtmlContent.Meta(document, "og:image", "og:image"), sourceUri),
            sourceUri.Host,
            Name,
            [],
            string.IsNullOrWhiteSpace(content) ? "No article body could be identified in the page." : null,
            false,
            "SanitizedHtml");
    }
}
