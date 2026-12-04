using System.Xml.Linq;
using ArticleReader.Application.Articles;

namespace ArticleReader.ContentExtraction.Extraction;

public sealed class RssArticleExtractor : IArticleExtractionProvider
{
    public string Name => "rss";
    public int Priority => 150;
    public bool CanHandle(string contentType, string body) =>
        contentType.Contains("xml", StringComparison.OrdinalIgnoreCase)
        || body.TrimStart().StartsWith("<?xml", StringComparison.OrdinalIgnoreCase)
        || body.Contains("<rss", StringComparison.OrdinalIgnoreCase)
        || body.Contains("<feed", StringComparison.OrdinalIgnoreCase);

    public ArticleExtractionResult? Extract(string body, Uri sourceUri) => Extract(body, sourceUri, null);

    public ArticleExtractionResult? Extract(string body, Uri sourceUri, Uri? expectedArticleUri)
    {
        try
        {
            var root = XDocument.Parse(body).Root;
            var items = root?.Descendants().Where(node => node.Name.LocalName is "item" or "entry") ?? [];
            var item = expectedArticleUri is null
                ? items.FirstOrDefault()
                : items.FirstOrDefault(node => HasMatchingLink(node, expectedArticleUri));
            if (item is null) return null;
            var title = item.Elements().FirstOrDefault(element => element.Name.LocalName == "title")?.Value;
            var description = item.Elements().FirstOrDefault(element => element.Name.LocalName is "description" or "summary")?.Value;
            var content = item.Elements().FirstOrDefault(element => element.Name.LocalName is "encoded" or "content")?.Value ?? description;
            var author = item.Elements().FirstOrDefault(element => element.Name.LocalName is "creator" or "author")?.Value;
            var date = item.Elements().FirstOrDefault(element => element.Name.LocalName is "pubDate" or "published" or "updated")?.Value;
            var text = HtmlContent.Normalize(new AngleSharp.Html.Parser.HtmlParser().ParseDocument(content ?? string.Empty).Body?.TextContent);
            return new ArticleExtractionResult(
                !string.IsNullOrWhiteSpace(text), title, author, description,
                HtmlContent.ParseDate(date), text, null, sourceUri.Host, Name, [],
                string.IsNullOrWhiteSpace(text) ? "The feed item did not include article text." : null);
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }

    private static bool HasMatchingLink(XElement item, Uri expectedArticleUri)
    {
        foreach (var link in item.Elements().Where(element => element.Name.LocalName == "link"))
        {
            var candidate = link.Attribute("href")?.Value ?? link.Value;
            if (Uri.TryCreate(candidate?.Trim(), UriKind.Absolute, out var linkUri)
                && Uri.Compare(linkUri, expectedArticleUri, UriComponents.SchemeAndServer | UriComponents.Path,
                    UriFormat.SafeUnescaped, StringComparison.OrdinalIgnoreCase) == 0)
                return true;
        }

        return false;
    }
}
