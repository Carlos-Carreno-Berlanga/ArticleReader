using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace ArticleReader.ContentExtraction.Extraction;

/// <summary>Converts extracted article fragments to a small, safe HTML vocabulary.</summary>
public static class ArticleMarkupSanitizer
{
    private static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase)
    { "p", "h2", "h3", "h4", "h5", "a", "img", "ul", "ol", "li", "blockquote", "strong", "em", "b", "i", "br", "code", "pre", "sub", "sup", "del", "s", "hr" };
    private static readonly HashSet<string> DropWithContents = new(StringComparer.OrdinalIgnoreCase)
    { "script", "style", "iframe", "object", "embed", "svg", "math", "form", "template" };

    public static string Sanitize(string markup, Uri sourceUri)
    {
        var document = new HtmlParser().ParseDocument("<body></body>");
        var fragment = new HtmlParser().ParseFragment(markup, document.Body!);
        foreach (var node in fragment.ToArray()) document.Body!.AppendChild(node);
        Clean(document.Body!, sourceUri);
        return document.Body!.InnerHtml;
    }

    public static string? ResolveSafeUrl(string? value, Uri sourceUri) =>
        !string.IsNullOrWhiteSpace(value)
        && !value.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
        && Uri.TryCreate(sourceUri, value, out var uri)
        && uri.Scheme is "http" or "https"
        && string.IsNullOrEmpty(uri.UserInfo)
            ? uri.AbsoluteUri
            : null;

    private static void Clean(IElement parent, Uri sourceUri)
    {
        foreach (var element in parent.Children.ToArray())
        {
            if (DropWithContents.Contains(element.LocalName)) { element.Remove(); continue; }
            if (element.LocalName.Equals("noscript", StringComparison.OrdinalIgnoreCase))
            {
                ExpandNoscriptFallback(element);
                Clean(parent, sourceUri);
                return;
            }
            if (element.LocalName.Equals("picture", StringComparison.OrdinalIgnoreCase))
            {
                var sourceSet = element.QuerySelector("source[data-srcset],source[srcset]")?.GetAttribute("data-srcset")
                    ?? element.QuerySelector("source[srcset]")?.GetAttribute("srcset");
                var image = element.QuerySelector("img");
                if (!string.IsNullOrWhiteSpace(sourceSet) && image is not null && !image.HasAttribute("data-srcset"))
                    image.SetAttribute("data-srcset", sourceSet);
            }
            Clean(element, sourceUri);
            if (!Allowed.Contains(element.LocalName))
            {
                element.Replace(element.ChildNodes.ToArray());
                continue;
            }

            if (element.LocalName.Equals("img", StringComparison.OrdinalIgnoreCase))
            {
                SanitizeImage(element, sourceUri);
                continue;
            }

            var oldHref = element.GetAttribute("href");
            foreach (var attribute in element.Attributes.ToArray()) element.RemoveAttribute(attribute.Name);
            if (element.LocalName.Equals("a", StringComparison.OrdinalIgnoreCase))
            {
                var href = ResolveSafeUrl(oldHref, sourceUri);
                if (href is null)
                {
                    element.Replace(element.ChildNodes.ToArray());
                    continue;
                }
                element.SetAttribute("href", href);
                element.SetAttribute("target", "_blank");
                element.SetAttribute("rel", "noopener noreferrer");
            }
        }
    }

    private static void SanitizeImage(IElement image, Uri sourceUri)
    {
        var originalAttributes = image.Attributes.ToDictionary(attribute => attribute.Name, attribute => attribute.Value,
            StringComparer.OrdinalIgnoreCase);
        var sourceValues = new[] { "data-srcset", "srcset", "data-src", "data-lazy-src", "src" }
            .Select(name => originalAttributes.TryGetValue(name, out var value) ? value : null)
            .Where(value => value is not null)
            .Cast<string>()
            .Concat(image.ParentElement?.LocalName.Equals("picture", StringComparison.OrdinalIgnoreCase) == true
                ? image.ParentElement.QuerySelectorAll("source[srcset],source[data-srcset]")
                    .SelectMany(source => new[] { source.GetAttribute("data-srcset"), source.GetAttribute("srcset") })
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .Cast<string>()
                : []);
        var resolved = sourceValues.SelectMany(value => ExpandSourceSet(value))
            .Select(value => (Value: value, Url: ResolveSafeUrl(value, sourceUri)))
            .FirstOrDefault(candidate => candidate.Url is not null && !LooksDecorative(candidate.Value!, originalAttributes));

        if (resolved.Url is null || IsMarkedDecorative(originalAttributes))
        {
            image.Remove();
            return;
        }

        var alt = originalAttributes.TryGetValue("alt", out var altText) ? altText.Trim() : string.Empty;
        foreach (var attribute in image.Attributes.ToArray()) image.RemoveAttribute(attribute.Name);
        image.SetAttribute("src", resolved.Url);
        image.SetAttribute("alt", alt);
        image.SetAttribute("loading", "lazy");
        image.SetAttribute("decoding", "async");
        image.SetAttribute("referrerpolicy", "no-referrer");
    }

    private static IEnumerable<string> ExpandSourceSet(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(candidate => candidate.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault())
            .Where(candidate => !string.IsNullOrWhiteSpace(candidate))
            .Cast<string>();

    private static void ExpandNoscriptFallback(IElement element)
    {
        var parent = element.ParentElement;
        if (parent is null) { element.Remove(); return; }
        var html = element.ChildElementCount > 0 ? element.InnerHtml : element.TextContent;
        var nodes = new HtmlParser().ParseFragment(html, parent).ToArray();
        element.Replace(nodes);
    }

    private static bool LooksDecorative(string value, IReadOnlyDictionary<string, string> attributes)
    {
        if (IsMarkedDecorative(attributes)) return true;
        if (IsTiny(attributes, "width") || IsTiny(attributes, "height")) return true;
        var path = value.Split('?', '#')[0];
        var filename = path[(path.LastIndexOf('/') + 1)..];
        return new[] { "pixel", "tracking", "tracker", "beacon", "spacer", "transparent", "analytics" }
            .Any(token => filename.Contains(token, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsMarkedDecorative(IReadOnlyDictionary<string, string> attributes)
    {
        if (attributes.TryGetValue("aria-hidden", out var hidden) && hidden.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
        if (attributes.TryGetValue("role", out var role) && role is "presentation" or "none") return true;
        if (attributes.TryGetValue("class", out var className)
            && new[] { "decorative", "spacer", "tracking", "avatar", "logo" }
                .Any(token => className.Contains(token, StringComparison.OrdinalIgnoreCase))) return true;
        return false;
    }

    private static bool IsTiny(IReadOnlyDictionary<string, string> attributes, string name) =>
        attributes.TryGetValue(name, out var value) && int.TryParse(value, out var dimension) && dimension <= 1;
}
