using AngleSharp.Html.Parser;
using ArticleReader.Application.Articles;

namespace ArticleReader.ContentExtraction.Extraction;

/// <summary>Ranks image candidates using page semantics and declared dimensions; it never downloads images.</summary>
internal static class ImageMetadataExtractor
{
    public static IReadOnlyList<ExtractedImage> Extract(string html, Uri sourceUri, string? featuredImage)
    {
        var document = new HtmlParser().ParseDocument(html);
        var candidates = new Dictionary<string, Candidate>(StringComparer.OrdinalIgnoreCase);
        void Add(string? value, string? alt, int? width, int? height, bool semantic, bool lead = false)
        {
            var safe = ArticleMarkupSanitizer.ResolveSafeUrl(value, sourceUri);
            if (safe is null) return;
            var area = (long)(width ?? 0) * (height ?? 0);
            if (width is <= 1 || height is <= 1 || area > 0 && area < 40_000) return;
            var score = 45d
                + Math.Min(25, area <= 0 ? 0 : Math.Log10(area / 40_000d + 1) * 13)
                + (!string.IsNullOrWhiteSpace(alt) ? 10 : 0)
                + (semantic ? 12 : 0)
                + (lead ? 30 : 0)
                + (width is > 0 && height is > 0 && (double)width / height is >= 1.2 and <= 2.2 ? 8 : 0);
            var candidate = new Candidate(safe, Math.Round(Math.Min(100, score), 1), width, height);
            if (!candidates.TryGetValue(safe, out var existing) || candidate.Score > existing.Score)
                candidates[safe] = candidate;
        }

        foreach (var image in document.QuerySelectorAll("img[src],img[data-src],img[data-lazy-src]"))
        {
            var source = image.GetAttribute("src") ?? image.GetAttribute("data-src") ?? image.GetAttribute("data-lazy-src");
            Add(source, image.GetAttribute("alt"), ParseDimension(image.GetAttribute("width")),
                ParseDimension(image.GetAttribute("height")),
                image.Closest("article, main, [itemprop='articleBody']") is not null,
                image.Closest("header figure") is not null);
        }

        var metaImage = document.QuerySelector("meta[property='og:image'],meta[name='twitter:image']");
        Add(metaImage?.GetAttribute("content"), null,
            ParseDimension(document.QuerySelector("meta[property='og:image:width']")?.GetAttribute("content")),
            ParseDimension(document.QuerySelector("meta[property='og:image:height']")?.GetAttribute("content")), true);
        Add(featuredImage, null, null, null, true);

        var ranked = candidates.Values.OrderByDescending(item => item.Score).ThenBy(item => item.Url, StringComparer.Ordinal).ToArray();
        var heroUrl = ranked.FirstOrDefault()?.Url;
        return ranked.Select(item => new ExtractedImage(item.Url, item.Score, item.Width, item.Height,
            string.Equals(item.Url, heroUrl, StringComparison.OrdinalIgnoreCase))).ToArray();
    }

    private static int? ParseDimension(string? value) => int.TryParse(value, out var parsed) && parsed > 0 ? parsed : null;
    private sealed record Candidate(string Url, double Score, int? Width, int? Height);
}
