using ArticleReader.Domain.Articles;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ArticleReader.Application.Articles;

public sealed class ArticleService(
    IArticleRepository repository,
    IUnitOfWork unitOfWork,
    IArticleExtractor extractor,
    ILogger<ArticleService>? logger = null)
{
    private readonly ILogger<ArticleService> _logger = logger ?? NullLogger<ArticleService>.Instance;

    public async Task<SubmitArticleResult> SubmitAsync(string url, CancellationToken cancellationToken)
    {
        ArticleUrl articleUrl;
        try
        {
            articleUrl = ArticleUrl.Parse(url);
        }
        catch (ArgumentException exception)
        {
            _logger.LogWarning("Article submission rejected during URL validation: {ValidationError}", exception.Message);
            throw;
        }

        _logger.LogInformation("Article submission started for {SourceDomain}", articleUrl.SourceDomain);
        var existing = await repository.GetByNormalizedUrlAsync(articleUrl.Normalized, cancellationToken);
        if (existing is not null)
        {
            _logger.LogInformation("Article submission matched an existing record {ArticleId} for {SourceDomain}; extraction skipped", existing.Id, articleUrl.SourceDomain);
            return new SubmitArticleResult(existing, true);
        }

        var article = Article.Create(url);
        var attempt = article.BeginExtraction();
        _logger.LogInformation("Article record {ArticleId} created; extraction attempt {AttemptId} started for {SourceDomain}", article.Id, attempt.Id, article.SourceDomain);
        try
        {
            await repository.AddAsync(article, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogError(exception, "Article record could not be staged for persistence {ArticleId} from {SourceDomain}; failure type {FailureType}", article.Id, article.SourceDomain, exception.GetType().Name);
            throw;
        }

        try
        {
            var result = await extractor.ExtractAsync(article.OriginalUrl, cancellationToken);
            ApplyResult(article, attempt, result);
            LogExtractionResult(article, result);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Article extraction was cancelled for {ArticleId} from {SourceDomain}", article.Id, article.SourceDomain);
            article.FailExtraction(attempt, "Extraction was cancelled.");
            await SaveChangesAsync(article.Id, "save cancelled extraction", CancellationToken.None);
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Unexpected article extraction error for {ArticleId} from {SourceDomain}; failure type {FailureType}", article.Id, article.SourceDomain, exception.GetType().Name);
            article.FailExtraction(attempt, "An unexpected error occurred while extracting this article.");
        }
        await SaveChangesAsync(article.Id, "save submitted article", cancellationToken);
        return new SubmitArticleResult(article, false);
    }

    public Task<Article?> GetByIdAsync(Guid id, CancellationToken cancellationToken) => repository.GetByIdAsync(id, cancellationToken);

    public async Task<Article?> GetByUrlAsync(string url, CancellationToken cancellationToken)
    {
        var normalized = ArticleUrl.Parse(url).Normalized;
        return await repository.GetByNormalizedUrlAsync(normalized, cancellationToken);
    }

    public async Task<ArticlePage> GetPageAsync(int page, int pageSize, string? search, CancellationToken cancellationToken)
    {
        if (page < 1) throw new ArgumentOutOfRangeException(nameof(page));
        if (pageSize is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(pageSize));
        var items = await repository.GetPageAsync(page, pageSize, search, cancellationToken);
        var count = await repository.CountAsync(search, cancellationToken);
        return new ArticlePage(items, page, pageSize, count);
    }

    public Task<IReadOnlyList<ArticleDomain>> GetDomainsAsync(CancellationToken cancellationToken) =>
        repository.GetDomainsAsync(cancellationToken);

    public async Task<ArticlePage> GetPageByDomainAsync(string domain, int page, int pageSize, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(domain)) throw new ArgumentException("A domain is required.", nameof(domain));
        if (page < 1) throw new ArgumentOutOfRangeException(nameof(page));
        if (pageSize is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(pageSize));
        var items = await repository.GetPageByDomainAsync(domain, page, pageSize, cancellationToken);
        var count = await repository.CountByDomainAsync(domain, cancellationToken);
        return new ArticlePage(items, page, pageSize, count);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var article = await repository.GetByIdAsync(id, cancellationToken);
        if (article is null) return false;
        repository.Remove(article);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<Article?> RetryAsync(Guid id, CancellationToken cancellationToken)
    {
        var article = await repository.GetByIdAsync(id, cancellationToken);
        if (article is null) return null;
        var attempt = article.BeginExtraction();
        repository.AddExtractionAttempt(attempt);
        _logger.LogInformation("Article extraction retry started for {ArticleId} from {SourceDomain}; attempt {AttemptId}", article.Id, article.SourceDomain, attempt.Id);
        try
        {
            var result = await extractor.ExtractAsync(article.OriginalUrl, cancellationToken);
            ApplyResult(article, attempt, result);
            LogExtractionResult(article, result);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Article extraction retry was cancelled for {ArticleId} from {SourceDomain}", article.Id, article.SourceDomain);
            article.FailExtraction(attempt, "Extraction was cancelled.");
            await SaveChangesAsync(article.Id, "save cancelled retry", CancellationToken.None);
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Unexpected article extraction error during retry for {ArticleId} from {SourceDomain}; failure type {FailureType}", article.Id, article.SourceDomain, exception.GetType().Name);
            article.FailExtraction(attempt, "An unexpected error occurred while extracting this article.");
        }
        await SaveChangesAsync(article.Id, "save retried article", cancellationToken);
        return article;
    }

    public async Task<Article?> ImportContentAsync(Guid id, string content, string? title, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(content))
            throw new ArgumentException("Paste the article text you want to save.", nameof(content));

        var normalizedContent = content.Trim();
        if (normalizedContent.Length > 1_000_000)
            throw new ArgumentException("Article text cannot exceed 1,000,000 characters.", nameof(content));
        if (title?.Length > 512)
            throw new ArgumentException("Article title cannot exceed 512 characters.", nameof(title));

        var article = await repository.GetByIdAsync(id, cancellationToken);
        if (article is null) return null;

        var attempt = article.BeginExtraction();
        repository.AddExtractionAttempt(attempt);
        article.CompleteExtraction(attempt, new ArticleExtractionData(
            string.IsNullOrWhiteSpace(title) ? article.Title : title.Trim(),
            article.Author,
            article.Description,
            article.PublishedAt,
            normalizedContent,
            article.FeaturedImageUrl,
            "user-provided",
            ["Text supplied by the user; Article Reader did not fetch or verify the source."]));

        _logger.LogInformation("User-provided article text saved for {ArticleId} from {SourceDomain}; {CharacterCount} characters", article.Id, article.SourceDomain, normalizedContent.Length);
        await SaveChangesAsync(article.Id, "save user-provided article text", cancellationToken);
        return article;
    }

    private void LogExtractionResult(Article article, ArticleExtractionResult result)
    {
        if (!result.Success || string.IsNullOrWhiteSpace(result.MainContent))
        {
            _logger.LogWarning("Article extraction did not produce readable content for {ArticleId} from {SourceDomain}; unavailable: {IsUnavailable}, warning count: {WarningCount}", article.Id, article.SourceDomain, result.IsUnavailable, result.Warnings.Count);
            return;
        }

        _logger.LogInformation("Article extraction completed for {ArticleId} from {SourceDomain}; method: {ExtractionMethod}, content length: {ContentLength}, warning count: {WarningCount}", article.Id, article.SourceDomain, result.ExtractionMethod ?? "unknown", result.MainContent.Length, result.Warnings.Count);
    }

    private async Task SaveChangesAsync(Guid articleId, string operation, CancellationToken cancellationToken)
    {
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            _logger.LogInformation("Persistence completed for article {ArticleId} during {PersistenceOperation}", articleId, operation);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Persistence was cancelled for article {ArticleId} during {PersistenceOperation}", articleId, operation);
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Persistence failed for article {ArticleId} during {PersistenceOperation}; failure type {FailureType}", articleId, operation, exception.GetType().Name);
            throw;
        }
    }

    private static void ApplyResult(Article article, ExtractionAttempt attempt, ArticleExtractionResult result)
    {
        if (!result.Success || string.IsNullOrWhiteSpace(result.MainContent))
        {
            article.FailExtraction(attempt, result.Error ?? "No readable article content was available.", result.IsUnavailable);
            return;
        }

        article.CompleteExtraction(attempt, new ArticleExtractionData(
            result.Title,
            result.Author,
            result.Description,
            result.PublishedAt,
            result.MainContent,
            result.FeaturedImageUrl,
            result.ExtractionMethod ?? "unknown",
            result.Warnings,
            result.ContentFormat));
    }
}
