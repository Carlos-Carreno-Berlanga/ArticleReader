using System.Text.Json;
using AngleSharp.Html.Parser;
using ArticleReader.Application.Articles;

namespace ArticleReader.ContentExtraction.Extraction;

public sealed class JsonLdArticleExtractor : IArticleExtractionProvider
{
    private static readonly string[] ArticleTypes = ["Article", "NewsArticle", "BlogPosting", "ReportageNewsArticle"];
    public string Name => "json-ld";
    public int Priority => 100;
    public bool CanHandle(string contentType, string body) =>
        body.Contains("application/ld+json", StringComparison.OrdinalIgnoreCase);

    public ArticleExtractionResult? Extract(string body, Uri sourceUri)
    {
        var document = new HtmlParser().ParseDocument(body);
        var warnings = new List<string>();
        foreach (var script in document.QuerySelectorAll("script[type='application/ld+json']"))
        {
            try
            {
                using var json = JsonDocument.Parse(script.TextContent);
                var article = FindArticle(json.RootElement);
                if (article is null)
                    continue;

                var content = ReadString(article.Value, "articleBody");
                var articleBodyIsHtml = !string.IsNullOrWhiteSpace(content) && content.Contains('<');
                if (articleBodyIsHtml)
                    content = new HtmlParser().ParseDocument(content!).Body?.TextContent;
                if (string.IsNullOrWhiteSpace(content))
                    content = HtmlContent.Extract(body);

                var sanitizedMarkup = articleBodyIsHtml
                    ? ArticleMarkupSanitizer.Sanitize(ReadString(article.Value, "articleBody")!, sourceUri)
                    : HtmlContent.ExtractMarkup(body, sourceUri);
                var hasInlineImages = sanitizedMarkup.Contains("<img", StringComparison.OrdinalIgnoreCase);
                var extractedContent = articleBodyIsHtml || hasInlineImages
                    ? sanitizedMarkup
                    : HtmlContent.Normalize(content);
                var contentFormat = articleBodyIsHtml || hasInlineImages ? "SanitizedHtml" : "PlainText";

                return new ArticleExtractionResult(
                    !string.IsNullOrWhiteSpace(content),
                    ReadString(article.Value, "headline") ?? ReadString(article.Value, "name"),
                    ReadPerson(article.Value, "author"),
                    ReadString(article.Value, "description"),
                    HtmlContent.ParseDate(ReadString(article.Value, "datePublished")),
                    extractedContent,
                    ResolveImage(ReadString(article.Value, "image"), sourceUri),
                    sourceUri.Host,
                    Name,
                    [],
                    string.IsNullOrWhiteSpace(content) ? "JSON-LD article metadata did not include readable content." : null,
                    false,
                    contentFormat);
            }
            catch (JsonException)
            {
                warnings.Add("Malformed JSON-LD metadata was ignored.");
            }
        }

        return warnings.Count == 0 ? null : new ArticleExtractionResult(false, null, null, null, null,
            null, null, sourceUri.Host, Name, warnings, "Structured article metadata was malformed.");
    }

    private static JsonElement? FindArticle(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                if (FindArticle(item) is { } result) return result;
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty("@type", out var type))
            {
                string?[] types;
                if (type.ValueKind == JsonValueKind.Array)
                    types = type.EnumerateArray().Select(value => value.GetString()).ToArray();
                else
                    types = [type.GetString()];

                if (types.Any(IsArticleType))
                    return element;
            }

            if (element.TryGetProperty("@graph", out var graph) && FindArticle(graph) is { } graphResult)
                return graphResult;
        }

        return null;
    }

    private static bool IsArticleType(string? type)
    {
        if (string.IsNullOrWhiteSpace(type)) return false;
        var shortType = type[(Math.Max(type.LastIndexOf('/'), type.LastIndexOf('#')) + 1)..];
        return ArticleTypes.Contains(shortType, StringComparer.OrdinalIgnoreCase);
    }

    private static string? ReadString(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value)) return null;
        if (value.ValueKind == JsonValueKind.String) return value.GetString();
        if (value.ValueKind == JsonValueKind.Array) return value.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.String ? item.GetString() : null).FirstOrDefault(item => item is not null);
        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("url", out var url) && url.ValueKind == JsonValueKind.String) return url.GetString();
        return null;
    }

    private static string? ReadPerson(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Array) value = value.EnumerateArray().FirstOrDefault();
        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("name", out var name)) return name.GetString();
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static string? ResolveImage(string? image, Uri sourceUri) =>
        ArticleMarkupSanitizer.ResolveSafeUrl(image, sourceUri);
}
