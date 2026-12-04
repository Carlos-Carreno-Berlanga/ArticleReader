using ArticleReader.Application.Articles;
using ArticleReader.Domain.Articles;

namespace ArticleReader.Api.Endpoints;

public static class ArticleEndpoints
{
    public static IEndpointRouteBuilder MapArticleEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/articles").WithTags("Articles");
        group.MapPost("", SubmitAsync).WithName("SubmitArticle").WithSummary("Extract and save a publicly accessible article.");
        group.MapGet("", GetPageAsync).WithName("GetArticles");
        group.MapGet("/domains", GetDomainsAsync).WithName("GetArticleDomains");
        group.MapGet("/domains/{domain}", GetDomainPageAsync).WithName("GetArticlesByDomain");
        group.MapGet("/by-url", GetByUrlAsync).WithName("GetArticleByUrl");
        group.MapGet("/{id:guid}", GetByIdAsync).WithName("GetArticleById");
        group.MapDelete("/{id:guid}", DeleteAsync).WithName("DeleteArticle");
        group.MapPost("/{id:guid}/extract", RetryAsync).WithName("RetryArticleExtraction");
        group.MapPost("/{id:guid}/import", ImportContentAsync).WithName("ImportArticleContent").WithSummary("Save article text supplied by a user who can legitimately access it.");
        return endpoints;
    }

    private static async Task<IResult> SubmitAsync(SubmitArticleRequest request, ArticleService service, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Url))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["url"] = ["Article URL is required."] });
        try
        {
            var result = await service.SubmitAsync(request.Url, cancellationToken);
            var response = ArticleDto.From(result.Article, result.WasAlreadySaved);
            return result.WasAlreadySaved ? Results.Ok(response) : Results.Created($"/api/articles/{result.Article.Id}", response);
        }
        catch (ArgumentException exception)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["url"] = [exception.Message] });
        }
    }

    private static async Task<IResult> GetPageAsync(int? page, int? pageSize, string? search, ArticleService service, CancellationToken cancellationToken)
    {
        var currentPage = page is null or <= 0 ? 1 : page.Value;
        var currentPageSize = pageSize is null or <= 0 ? 20 : pageSize.Value;
        if (currentPageSize > 100)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["pageSize"] = ["Page size cannot exceed 100."] });
        var result = await service.GetPageAsync(currentPage, currentPageSize, search, cancellationToken);
        return Results.Ok(new ArticlePageDto(result.Items.Select(article => ArticleDto.From(article)).ToArray(), result.Page, result.PageSize, result.TotalCount));
    }

    private static async Task<IResult> GetDomainsAsync(ArticleService service, CancellationToken cancellationToken)
    {
        var domains = await service.GetDomainsAsync(cancellationToken);
        return Results.Ok(domains.Select(domain => new ArticleDomainDto(domain.Name, domain.ArticleCount)).ToArray());
    }

    private static async Task<IResult> GetDomainPageAsync(string domain, int? page, int? pageSize, ArticleService service, CancellationToken cancellationToken)
    {
        var currentPage = page is null or <= 0 ? 1 : page.Value;
        var currentPageSize = pageSize is null or <= 0 ? 20 : pageSize.Value;
        if (currentPageSize > 100)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["pageSize"] = ["Page size cannot exceed 100."] });
        var result = await service.GetPageByDomainAsync(domain, currentPage, currentPageSize, cancellationToken);
        return Results.Ok(new ArticlePageDto(result.Items.Select(article => ArticleDto.From(article)).ToArray(), result.Page, result.PageSize, result.TotalCount));
    }

    private static async Task<IResult> GetByUrlAsync(string url, ArticleService service, CancellationToken cancellationToken)
    {
        try
        {
            var article = await service.GetByUrlAsync(url, cancellationToken);
            return article is null ? Results.NotFound() : Results.Ok(ArticleDto.From(article));
        }
        catch (ArgumentException exception)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["url"] = [exception.Message] });
        }
    }

    private static async Task<IResult> GetByIdAsync(Guid id, ArticleService service, CancellationToken cancellationToken)
    {
        var article = await service.GetByIdAsync(id, cancellationToken);
        return article is null ? Results.NotFound() : Results.Ok(ArticleDto.From(article));
    }

    private static async Task<IResult> DeleteAsync(Guid id, ArticleService service, CancellationToken cancellationToken) =>
        await service.DeleteAsync(id, cancellationToken) ? Results.NoContent() : Results.NotFound();

    private static async Task<IResult> RetryAsync(Guid id, ArticleService service, CancellationToken cancellationToken)
    {
        try
        {
            var article = await service.RetryAsync(id, cancellationToken);
            return article is null ? Results.NotFound() : Results.Ok(ArticleDto.From(article));
        }
        catch (InvalidOperationException exception)
        {
            return Results.Conflict(new { error = exception.Message });
        }
    }

    private static async Task<IResult> ImportContentAsync(Guid id, ImportArticleContentRequest request, ArticleService service, CancellationToken cancellationToken)
    {
        try
        {
            var article = await service.ImportContentAsync(id, request.Content, request.Title, cancellationToken);
            return article is null ? Results.NotFound() : Results.Ok(ArticleDto.From(article));
        }
        catch (ArgumentException exception)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["content"] = [exception.Message] });
        }
    }
}

public sealed record SubmitArticleRequest(string Url);
public sealed record ImportArticleContentRequest(string Content, string? Title);
public sealed record ArticlePageDto(IReadOnlyList<ArticleDto> Items, int Page, int PageSize, int TotalCount);
public sealed record ArticleDomainDto(string Name, int ArticleCount);
public sealed record ArticleDto(
    Guid Id, string OriginalUrl, string NormalizedUrl, string Title, string? Author,
    string? Description, DateTimeOffset? PublishedAt, string? ExtractedContent, string ContentFormat,
    string? FeaturedImageUrl, string SourceDomain, string ExtractionStatus,
    string? ExtractionError, IReadOnlyList<string> Warnings, DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt, bool WasAlreadySaved = false)
{
    public static ArticleDto From(Article article, bool wasAlreadySaved = false)
    {
        var latest = article.ExtractionAttempts.OrderByDescending(attempt => attempt.StartedAt).FirstOrDefault();
        var warnings = latest?.Warnings?.Split('\n', StringSplitOptions.RemoveEmptyEntries) ?? [];
        return new ArticleDto(article.Id, article.OriginalUrl, article.NormalizedUrl, article.Title, article.Author,
            article.Description, article.PublishedAt, article.ExtractedContent, article.ContentFormat, article.FeaturedImageUrl,
            article.SourceDomain, article.ExtractionStatus.ToString(), article.ExtractionError,
            warnings, article.CreatedAt, article.UpdatedAt, wasAlreadySaved);
    }
}
