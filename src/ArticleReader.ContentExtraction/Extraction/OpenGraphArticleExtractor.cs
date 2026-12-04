using AngleSharp.Html.Parser;
using ArticleReader.Application.Articles;

namespace ArticleReader.ContentExtraction.Extraction;

public sealed class OpenGraphArticleExtractor : IArticleExtractionProvider
{
    public string Name => "open-graph";
    public int Priority => 200;
    public bool CanHandle(string contentType, string body) => body.Contains("og:", StringComparison.OrdinalIgnoreCase);

    public ArticleExtractionResult? Extract(string body, Uri sourceUri)
    {
        var document = new HtmlParser().ParseDocument(body);
        var content = HtmlContent.Extract(body);
        var title = HtmlContent.Meta(document, "og:title", "og:title") ?? document.Title;
        var description = HtmlContent.Meta(document, "og:description", "og:description")
            ?? HtmlContent.Meta(document, "description");
        var image = HtmlContent.Meta(document, "og:image", "og:image");

        return new ArticleExtractionResult(
            !string.IsNullOrWhiteSpace(content), title,
            HtmlContent.Meta(document, "author") ?? HtmlContent.Meta(document, "article:author", "article:author"),
            description,
            HtmlContent.ParseDate(HtmlContent.Meta(document, "article:published_time", "article:published_time")),
            HtmlContent.ExtractMarkup(body, sourceUri),
            ResolveImage(image, sourceUri),
            sourceUri.Host, Name, [],
            string.IsNullOrWhiteSpace(content) ? "Open Graph metadata was present, but no article text was available." : null,
            false,
            "SanitizedHtml");
    }

    private static string? ResolveImage(string? image, Uri sourceUri) =>
        Uri.TryCreate(sourceUri, image, out var result) ? result.AbsoluteUri : null;
}
