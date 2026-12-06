namespace ArticleReader.Application.Articles;

public sealed record ArticleExtractionResult(
    bool Success,
    string? Title,
    string? Author,
    string? Description,
    DateTimeOffset? PublishedAt,
    string? MainContent,
    string? FeaturedImageUrl,
    string? SourceDomain,
    string? ExtractionMethod,
    IReadOnlyList<string> Warnings,
    string? Error,
    bool IsUnavailable = false,
    string ContentFormat = "PlainText",
    IReadOnlyList<ExtractedImage>? Images = null);

public sealed record ExtractedImage(string Url, double Score, int? Width, int? Height, bool IsHeroImage);
