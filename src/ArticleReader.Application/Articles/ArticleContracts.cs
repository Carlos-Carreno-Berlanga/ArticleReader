using ArticleReader.Domain.Articles;

namespace ArticleReader.Application.Articles;

public interface IArticleRepository
{
    Task<Article?> GetByIdAsync(Guid id, CancellationToken cancellationToken);
    Task<Article?> GetByNormalizedUrlAsync(string normalizedUrl, CancellationToken cancellationToken);
    Task<IReadOnlyList<Article>> GetPageAsync(int page, int pageSize, string? search, CancellationToken cancellationToken);
    Task<int> CountAsync(string? search, CancellationToken cancellationToken);
    Task<IReadOnlyList<ArticleDomain>> GetDomainsAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<Article>> GetPageByDomainAsync(string domain, int page, int pageSize, CancellationToken cancellationToken);
    Task<int> CountByDomainAsync(string domain, CancellationToken cancellationToken);
    Task AddAsync(Article article, CancellationToken cancellationToken);
    void AddExtractionAttempt(ExtractionAttempt attempt);
    void Remove(Article article);
}

public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken);
}

public interface IArticleExtractor
{
    Task<ArticleExtractionResult> ExtractAsync(string url, CancellationToken cancellationToken);
}

public interface IArticleExtractionProvider
{
    string Name { get; }
    int Priority { get; }
    bool CanHandle(string contentType, string body);
    ArticleExtractionResult? Extract(string body, Uri sourceUri);
}

public interface IArticleFetcher
{
    Task<ArticleFetchResult> FetchAsync(Uri uri, CancellationToken cancellationToken);
}

public interface IRenderedArticleFetcher
{
    Task<ArticleFetchResult> FetchRenderedAsync(Uri uri, CancellationToken cancellationToken);
}

public sealed record ArticleFetchResult(Uri FinalUri, string ContentType, string Body);

public sealed class ArticleUnavailableException(string message, bool isAccessDenied = false) : Exception(message)
{
    public bool IsAccessDenied { get; } = isAccessDenied;
}

public sealed record ArticlePage(IReadOnlyList<Article> Items, int Page, int PageSize, int TotalCount);
public sealed record ArticleDomain(string Name, int ArticleCount);

public sealed record SubmitArticleResult(Article Article, bool WasAlreadySaved);
