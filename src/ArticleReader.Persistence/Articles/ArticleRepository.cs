using ArticleReader.Application.Articles;
using ArticleReader.Domain.Articles;
using Microsoft.EntityFrameworkCore;

namespace ArticleReader.Persistence.Articles;

public sealed class ArticleRepository(ArticleDbContext dbContext) : IArticleRepository
{
    public Task<Article?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Articles.Include(article => article.ExtractionAttempts).SingleOrDefaultAsync(article => article.Id == id, cancellationToken);

    public Task<Article?> GetByNormalizedUrlAsync(string normalizedUrl, CancellationToken cancellationToken) =>
        dbContext.Articles.Include(article => article.ExtractionAttempts).SingleOrDefaultAsync(article => article.NormalizedUrl == normalizedUrl, cancellationToken);

    public async Task<IReadOnlyList<Article>> GetPageAsync(int page, int pageSize, string? search, CancellationToken cancellationToken)
    {
        return await Filter(search).OrderByDescending(article => article.CreatedAt)
            .Skip((page - 1) * pageSize).Take(pageSize).AsNoTracking().ToListAsync(cancellationToken);
    }

    public Task<int> CountAsync(string? search, CancellationToken cancellationToken) => Filter(search).CountAsync(cancellationToken);

    public async Task<IReadOnlyList<ArticleDomain>> GetDomainsAsync(CancellationToken cancellationToken)
    {
        var groups = await dbContext.Articles.AsNoTracking()
            .GroupBy(article => article.SourceDomain)
            .Select(group => new { Name = group.Key, ArticleCount = group.Count() })
            .OrderBy(group => group.Name)
            .ToListAsync(cancellationToken);
        return groups.Select(group => new ArticleDomain(group.Name, group.ArticleCount)).ToArray();
    }

    public async Task<IReadOnlyList<Article>> GetPageByDomainAsync(string domain, int page, int pageSize, CancellationToken cancellationToken) =>
        await dbContext.Articles.AsNoTracking()
            .Where(article => article.SourceDomain == domain)
            .OrderByDescending(article => article.CreatedAt)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(cancellationToken);

    public Task<int> CountByDomainAsync(string domain, CancellationToken cancellationToken) =>
        dbContext.Articles.CountAsync(article => article.SourceDomain == domain, cancellationToken);

    public Task AddAsync(Article article, CancellationToken cancellationToken) => dbContext.Articles.AddAsync(article, cancellationToken).AsTask();
    public void AddExtractionAttempt(ExtractionAttempt attempt) => dbContext.ExtractionAttempts.Add(attempt);
    public void Remove(Article article) => dbContext.Articles.Remove(article);

    private IQueryable<Article> Filter(string? search)
    {
        var query = dbContext.Articles.AsQueryable();
        if (string.IsNullOrWhiteSpace(search)) return query;
        var term = $"%{search.Trim()}%";
        return query.Where(article => EF.Functions.Like(article.Title, term)
            || (article.Author != null && EF.Functions.Like(article.Author, term))
            || EF.Functions.Like(article.SourceDomain, term));
    }
}
