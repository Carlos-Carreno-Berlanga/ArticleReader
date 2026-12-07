using AngleSharp.Html.Parser;
using System.Globalization;

namespace ArticleReader.ContentExtraction.Extraction;

internal static class HtmlContent
{
    public static string ExtractMarkup(string html, Uri sourceUri)
    {
        var document = new HtmlParser().ParseDocument(html);
        foreach (var node in document.QuerySelectorAll("script, style, nav, footer, header, aside, form, button, [aria-hidden='true']"))
            node.Remove();
        var selectors = new[] { "[itemprop='articleBody']", "article", "[role='main']", "main", ".article-body", ".article-content", ".post-content", ".entry-content", ".story-body", ".content-body" };
        var root = selectors.SelectMany(selector => document.QuerySelectorAll(selector)).Distinct()
            .Select(node => (Node: node, Text: Normalize(node.TextContent)))
            .Where(item => item.Text.Length > 0)
            .OrderByDescending(item => Score(item.Node, item.Text)).FirstOrDefault().Node ?? document.Body;
        return root is null || string.IsNullOrWhiteSpace(Normalize(root.TextContent))
            ? string.Empty
            : ArticleMarkupSanitizer.Sanitize(root.InnerHtml, sourceUri);
    }

    public static string Extract(string html)
    {
        var document = new HtmlParser().ParseDocument(html);
        foreach (var node in document.QuerySelectorAll("script, style, noscript, nav, footer, header, aside, form, button, [aria-hidden='true']"))
            node.Remove();

        var selectors = new[]
        {
            "[itemprop='articleBody']", "article", "[role='main']", "main",
            ".article-body", ".article-content", ".post-content", ".entry-content", ".story-body", ".content-body"
        };

        var candidates = selectors.SelectMany(selector => document.QuerySelectorAll(selector))
            .Distinct()
            .Select(node => (Node: node, Text: Normalize(node.TextContent)))
            .Where(item => item.Text.Length > 0)
            .OrderByDescending(item => Score(item.Node, item.Text))
            .ToArray();

        var root = candidates.FirstOrDefault().Node ?? document.Body;
        if (root is null)
            return string.Empty;

        var blocks = root.QuerySelectorAll("p, h2, h3, blockquote, li")
            .Select(node => Normalize(node.TextContent))
            .Where(text => text.Length > 0)
            .ToArray();

        return blocks.Length > 0 ? string.Join("\n\n", blocks) : Normalize(root.TextContent);
    }

    public static string? Meta(AngleSharp.Dom.IDocument document, string name, string? property = null)
    {
        var selector = property is null
            ? $"meta[name='{name}']"
            : $"meta[property='{property}']";
        return document.QuerySelector(selector)?.GetAttribute("content")?.Trim();
    }

    public static string Normalize(string? text) =>
        string.Join(' ', (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static DateTimeOffset? ParseDate(string? value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;

    public static int WordCount(string value) => value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    private static int Score(AngleSharp.Dom.IElement node, string text) =>
        text.Length + node.QuerySelectorAll("p").Length * 100;
}
