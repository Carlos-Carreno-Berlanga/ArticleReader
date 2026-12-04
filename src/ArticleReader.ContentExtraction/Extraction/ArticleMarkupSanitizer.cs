using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace ArticleReader.ContentExtraction.Extraction;

/// <summary>Converts extracted article fragments to a small, safe HTML vocabulary.</summary>
public static class ArticleMarkupSanitizer
{
    private static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase)
    { "p", "h2", "h3", "h4", "h5", "a", "ul", "ol", "li", "blockquote", "strong", "em", "b", "i", "br", "code", "pre", "sub", "sup", "del", "s", "hr" };
    private static readonly HashSet<string> DropWithContents = new(StringComparer.OrdinalIgnoreCase)
    { "script", "style", "iframe", "object", "embed", "svg", "math", "form", "template", "noscript" };

    public static string Sanitize(string markup, Uri sourceUri)
    {
        var document = new HtmlParser().ParseDocument("<body></body>");
        var fragment = new HtmlParser().ParseFragment(markup, document.Body!);
        foreach (var node in fragment.ToArray()) document.Body!.AppendChild(node);
        Clean(document.Body!, sourceUri);
        return document.Body!.InnerHtml;
    }

    private static void Clean(IElement parent, Uri sourceUri)
    {
        foreach (var element in parent.Children.ToArray())
        {
            if (DropWithContents.Contains(element.LocalName)) { element.Remove(); continue; }
            Clean(element, sourceUri);
            if (!Allowed.Contains(element.LocalName))
            {
                element.Replace(element.ChildNodes.ToArray());
                continue;
            }

            var oldHref = element.GetAttribute("href");
            foreach (var attribute in element.Attributes.ToArray()) element.RemoveAttribute(attribute.Name);
            if (element.LocalName.Equals("a", StringComparison.OrdinalIgnoreCase))
            {
                if (!Uri.TryCreate(sourceUri, oldHref, out var link) || link.Scheme is not ("http" or "https"))
                {
                    element.Replace(element.ChildNodes.ToArray());
                    continue;
                }
                element.SetAttribute("href", link.AbsoluteUri);
                element.SetAttribute("target", "_blank");
                element.SetAttribute("rel", "noopener noreferrer");
            }
        }
    }
}
