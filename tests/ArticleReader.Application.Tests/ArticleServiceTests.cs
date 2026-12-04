using ArticleReader.Application.Articles;
using ArticleReader.Domain.Articles;
using FluentAssertions;

namespace ArticleReader.Application.Tests;

public sealed class ArticleServiceTests
{
    [Fact]
    public async Task Submit_extracts_and_persists_article()
    {
        var repository = new TestRepository();
        var unitOfWork = new TestUnitOfWork();
        var extractor = new TestExtractor(_ => SuccessfulResult());
        var service = new ArticleService(repository, unitOfWork, extractor);

        var result = await service.SubmitAsync("https://example.com/story", CancellationToken.None);

        result.WasAlreadySaved.Should().BeFalse();
        result.Article.ExtractionStatus.Should().Be(ExtractionStatus.Succeeded);
        result.Article.ExtractedContent.Should().Be("A useful article body.");
        result.Article.ContentFormat.Should().Be("PlainText");
        unitOfWork.SaveCount.Should().Be(1);
    }

    [Fact]
    public async Task Duplicate_submission_returns_saved_article_without_extracting_again()
    {
        var repository = new TestRepository();
        var article = Article.Create("https://example.com/story");
        await repository.AddAsync(article, CancellationToken.None);
        var extractor = new TestExtractor(_ => throw new InvalidOperationException("Should not run"));
        var service = new ArticleService(repository, new TestUnitOfWork(), extractor);

        var result = await service.SubmitAsync("https://example.com/story#section", CancellationToken.None);

        result.WasAlreadySaved.Should().BeTrue();
        result.Article.Id.Should().Be(article.Id);
        extractor.CallCount.Should().Be(0);
    }

    [Fact]
    public async Task Failed_extraction_is_saved_as_failure()
    {
        var repository = new TestRepository();
        var unitOfWork = new TestUnitOfWork();
        var service = new ArticleService(repository, unitOfWork,
            new TestExtractor(_ => new ArticleExtractionResult(false, null, null, null, null, null, null, null, null, [], "Not available", true)));

        var result = await service.SubmitAsync("https://example.com/story", CancellationToken.None);

        result.Article.ExtractionStatus.Should().Be(ExtractionStatus.Unavailable);
        result.Article.ExtractionError.Should().Be("Not available");
        unitOfWork.SaveCount.Should().Be(1);
    }

    [Fact]
    public async Task Delete_removes_article_and_saves()
    {
        var repository = new TestRepository();
        var article = Article.Create("https://example.com/story");
        await repository.AddAsync(article, CancellationToken.None);
        var unitOfWork = new TestUnitOfWork();
        var service = new ArticleService(repository, unitOfWork, new TestExtractor(_ => SuccessfulResult()));

        (await service.DeleteAsync(article.Id, CancellationToken.None)).Should().BeTrue();
        unitOfWork.SaveCount.Should().Be(1);
        (await repository.GetByIdAsync(article.Id, CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task Cancellation_from_extractor_is_rethrown_after_recording_attempt()
    {
        var repository = new TestRepository();
        var unitOfWork = new TestUnitOfWork();
        var service = new ArticleService(repository, unitOfWork,
            new TestExtractor(_ => throw new OperationCanceledException()));
        using var source = new CancellationTokenSource();
        await source.CancelAsync();

        var action = () => service.SubmitAsync("https://example.com/story", source.Token);

        await action.Should().ThrowAsync<OperationCanceledException>();
        unitOfWork.SaveCount.Should().Be(1);
        repository.Items.Single().ExtractionStatus.Should().Be(ExtractionStatus.Failed);
    }

    private static ArticleExtractionResult SuccessfulResult() => new(
        true, "A title", "A. Writer", null, null, "A useful article body.", null,
        "example.com", "test", [], null);

    private sealed class TestExtractor(Func<string, ArticleExtractionResult> extract) : IArticleExtractor
    {
        public int CallCount { get; private set; }
        public Task<ArticleExtractionResult> ExtractAsync(string url, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CallCount++;
            return Task.FromResult(extract(url));
        }
    }

    private sealed class TestRepository : IArticleRepository
    {
        public List<Article> Items { get; } = [];
        public Task<Article?> GetByIdAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Items.SingleOrDefault(a => a.Id == id));
        public Task<Article?> GetByNormalizedUrlAsync(string normalizedUrl, CancellationToken cancellationToken) => Task.FromResult(Items.SingleOrDefault(a => a.NormalizedUrl == normalizedUrl));
        public Task<IReadOnlyList<Article>> GetPageAsync(int page, int pageSize, string? search, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Article>>(Items.Where(Matches(search)).OrderByDescending(a => a.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).ToArray());
        public Task<int> CountAsync(string? search, CancellationToken cancellationToken) => Task.FromResult(Items.Count(Matches(search)));
        public Task<IReadOnlyList<ArticleDomain>> GetDomainsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ArticleDomain>>(Items.GroupBy(article => article.SourceDomain).Select(group => new ArticleDomain(group.Key, group.Count())).OrderBy(domain => domain.Name).ToArray());
        public Task<IReadOnlyList<Article>> GetPageByDomainAsync(string domain, int page, int pageSize, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Article>>(Items.Where(article => article.SourceDomain == domain).OrderByDescending(article => article.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).ToArray());
        public Task<int> CountByDomainAsync(string domain, CancellationToken cancellationToken) => Task.FromResult(Items.Count(article => article.SourceDomain == domain));
        public Task AddAsync(Article article, CancellationToken cancellationToken) { Items.Add(article); return Task.CompletedTask; }
        public void AddExtractionAttempt(ExtractionAttempt attempt) { }
        public void Remove(Article article) => Items.Remove(article);
        private static Func<Article, bool> Matches(string? search) => a => string.IsNullOrWhiteSpace(search) || a.Title.Contains(search, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class TestUnitOfWork : IUnitOfWork
    {
        public int SaveCount { get; private set; }
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken) { SaveCount++; return Task.FromResult(1); }
    }
}
