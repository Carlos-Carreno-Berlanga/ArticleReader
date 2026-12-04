namespace ArticleReader.Web.Models;

public sealed record ArticleModel(
    Guid Id,
    string OriginalUrl,
    string NormalizedUrl,
    string Title,
    string? Author,
    string? Description,
    DateTimeOffset? PublishedAt,
    string? ExtractedContent,
    string ContentFormat,
    string? FeaturedImageUrl,
    string SourceDomain,
    string ExtractionStatus,
    string? ExtractionError,
    IReadOnlyList<string> Warnings,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    bool WasAlreadySaved = false);

public sealed record ArticlePageModel(IReadOnlyList<ArticleModel> Items, int Page, int PageSize, int TotalCount);
public sealed record ArticleDomainModel(string Name, int ArticleCount);

public sealed record SubmitArticleModel(string Url);

public sealed record ImportArticleContentModel(string? Title, string Content);
