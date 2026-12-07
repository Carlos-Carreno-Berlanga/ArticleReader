using ArticleReader.Application.Articles;
using ArticleReader.Domain.Articles;
using ArticleReader.Infrastructure.Fetching;
using System.Net;

namespace ArticleReader.Api.Endpoints;

public static class ArticleEndpoints
{
    private const string SLASH = "/";
    private const string IMAGE = "image/";
    private const string REQUESCANCELEDBYCLIENT = "the client canceled the request";

    public static IEndpointRouteBuilder MapArticleEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/extract", ExtractMetadataAsync).WithTags("Extraction").WithName("ExtractPageMetadata");
        var group = endpoints.MapGroup("/api/articles").WithTags("Articles");
        group.MapPost("", SubmitAsync).WithName("SubmitArticle").WithSummary("Extract and save a publicly accessible article.");
        group.MapGet("", GetPageAsync).WithName("GetArticles");
        group.MapGet("/domains", GetDomainsAsync).WithName("GetArticleDomains");
        group.MapGet("/domains/{domain}", GetDomainPageAsync).WithName("GetArticlesByDomain");
        group.MapGet("/by-url", GetByUrlAsync).WithName("GetArticleByUrl");
        group.MapGet("/{id:guid}", GetByIdAsync).WithName("GetArticleById");
        group.MapGet("/{id:guid}/image", GetImageAsync).WithName("GetArticleImage");
        group.MapDelete("/{id:guid}", DeleteAsync).WithName("DeleteArticle");
        group.MapPost("/{id:guid}/extract", RetryAsync).WithName("RetryArticleExtraction");
        group.MapPost("/{id:guid}/import", ImportContentAsync).WithName("ImportArticleContent").WithSummary("Save article text supplied by a user who can legitimately access it.");
        return endpoints;
    }

    private static async Task<IResult> ExtractMetadataAsync(ExtractPageRequest request, IArticleExtractor extractor, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.PageUrl))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["pageUrl"] = ["Page URL is required."] });
        try
        {
            var result = await extractor.ExtractAsync(request.PageUrl, cancellationToken);
            if (!result.Success)
                return Results.UnprocessableEntity(new { error = result.Error, warnings = result.Warnings });
            return Results.Ok(new ExtractPageResponse(request.PageUrl, result.Title, result.Description, result.Images ?? []));
        }
        catch (ArgumentException exception)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["pageUrl"] = [exception.Message] });
        }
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

    private static async Task<IResult> GetImageAsync(Guid id, string? url, ArticleService service,
        IHttpClientFactory clients, ILoggerFactory loggerFactory, HttpContext context, CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger("ArticleReader.Api.Images");
        var traceId = context.TraceIdentifier;

        if (string.IsNullOrWhiteSpace(url))
        {
            LogImageProxyRejection(logger, id, traceId, redirect: 0, imageUri: null, StatusCodes.Status400BadRequest,
                "the url query parameter is missing or empty");
            return Results.BadRequest();
        }

        var article = await service.GetByIdAsync(id, cancellationToken);
        if (article is null)
        {
            LogImageProxyRejection(logger, id, traceId, redirect: 0, imageUri: null, StatusCodes.Status404NotFound,
                "the article was not found");
            return Results.NotFound();
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var imageUri))
        {
            string? reason;
            if (url.StartsWith('/'))
            {
                reason = url.StartsWith("//", StringComparison.Ordinal)
                ? "the image URL is protocol-relative and must be an absolute https URL"
                : "the image URL is relative and must be an absolute https URL";
            }
            else
            {
                reason = url.StartsWith("//", StringComparison.Ordinal)
                ? "the image URL is protocol-relative and must be an absolute https URL"
                : $"the image URL is not an absolute URI (length {url.Length})";
            }

            LogImageProxyRejection(logger, id, traceId, redirect: 0, imageUri: null, StatusCodes.Status404NotFound, reason);
            return Results.NotFound();
        }

        if (GetImageUriValidationError(imageUri) is { } initialValidationError)
        {
            LogImageProxyRejection(logger, id, traceId, redirect: 0, imageUri, StatusCodes.Status404NotFound, initialValidationError);
            return Results.NotFound();
        }

        if (!Uri.TryCreate(article.OriginalUrl, UriKind.Absolute, out var sourceUri))
        {
            LogImageProxyRejection(logger, id, traceId, redirect: 0, imageUri, StatusCodes.Status400BadRequest,
                "the article's original URL is not a valid absolute URI");
            return Results.BadRequest();
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var redirect = 0;
        var attemptedUri = imageUri;
        try
        {
            var client = clients.CreateClient("article-fetcher");
            for (redirect = 0; redirect <= 3; redirect++)
            {
                attemptedUri = imageUri;
                // Article images may live on a CDN or another public host. Allow any public
                // HTTPS destination, but reject private, loopback, link-local, and reserved
                // addresses for the initial request and every redirect hop.
                if (GetImageUriValidationError(imageUri) is { } redirectValidationError)
                {
                    LogImageProxyRejection(logger, id, traceId, redirect, imageUri, StatusCodes.Status400BadRequest,
                        redirectValidationError);
                    return Results.BadRequest();
                }
                await PublicAddressPolicy.ResolveAndValidateAsync(imageUri.DnsSafeHost, timeout.Token);

                HttpResponseMessage? response = null;
                for (var attempt = 0; attempt < 3; attempt++)
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, imageUri);
                    request.Headers.UserAgent.ParseAdd("Mozilla/5.0 ArticleReader/1.0");
                    request.Headers.Accept.ParseAdd("image/avif,image/webp,image/*,*/*;q=0.8");
                    request.Headers.Referrer = new Uri(sourceUri.GetLeftPart(UriPartial.Authority) + SLASH);
                    response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                    if ((int)response.StatusCode is not (403 or 429 or 500 or 502 or 503 or 504) || attempt == 2) break;
                    var retryDelay = response.Headers.RetryAfter?.Delta;
                    response.Dispose();
                    await Task.Delay(retryDelay is { } delay && delay <= TimeSpan.FromSeconds(2)
                        ? delay : TimeSpan.FromMilliseconds(250 * (attempt + 1)), timeout.Token);
                }

                using (var imageResponse = response!)
                {
                    if ((int)imageResponse.StatusCode is >= 300 and < 400 && imageResponse.Headers.Location is { } location)
                    {
                        if (redirect == 3)
                        {
                            LogImageProxyRejection(logger, id, traceId, redirect, imageUri, StatusCodes.Status404NotFound,
                                "the redirect limit of 3 was exceeded");
                            return Results.NotFound();
                        }
                        if (!Uri.TryCreate(imageUri, location, out var redirectedUri) || redirectedUri is null)
                        {
                            LogImageProxyRejection(logger, id, traceId, redirect, imageUri, StatusCodes.Status404NotFound,
                                "the redirect location could not be resolved");
                            return Results.NotFound();
                        }
                        imageUri = redirectedUri;
                        continue;
                    }

                    var contentType = imageResponse.Content.Headers.ContentType?.MediaType;
                    var contentLength = imageResponse.Content.Headers.ContentLength;
                    string v = $"the upstream content type '{contentType}' is not an image";
                    string? contentTooBig = contentLength is > 10_000_000
                                ? $"the upstream content length {contentLength} exceeds the 10 MB limit"
                                : null;
                    string? imageHelper = contentType?.StartsWith(IMAGE, StringComparison.OrdinalIgnoreCase) != true
                            ? v
                            : contentTooBig;
                    var rejectionReason = !imageResponse.IsSuccessStatusCode
                        ? $"the upstream server returned HTTP {(int)imageResponse.StatusCode}"
                        : imageHelper;
                    if (rejectionReason is not null)
                    {
                        logger.LogWarning(
                            "Image proxy returned 404 for article {ArticleId} at redirect hop {Redirect} from {ImageHost}: {Reason}; content type {ContentType}; content length {ContentLength}; trace {TraceId}",
                            id, redirect, imageUri.Host, rejectionReason, contentType, contentLength, traceId);
                        return Results.NotFound();
                    }

                    await using var stream = await imageResponse.Content.ReadAsStreamAsync(timeout.Token);
                    using var buffer = new MemoryStream();
                    var chunk = new byte[16 * 1024];
                    while (true)
                    {
                        var read = await stream.ReadAsync(chunk, timeout.Token);
                        if (read == 0) break;
                        if (buffer.Length + read > 10_000_000)
                        {
                            logger.LogWarning(
                                "Image proxy returned 404 for article {ArticleId} at redirect hop {Redirect} from {ImageHost}: the image exceeded the 10 MB limit while streaming; trace {TraceId}",
                                id, redirect, imageUri.Host, traceId);
                            return Results.NotFound();
                        }
                        await buffer.WriteAsync(chunk.AsMemory(0, read), timeout.Token);
                    }
                    return Results.Bytes(buffer.ToArray(), imageResponse.Content.Headers.ContentType!.MediaType,
                        enableRangeProcessing: false);
                }
            }
            return Results.NotFound();
        }
        catch (Exception exception) when (exception is HttpRequestException or InvalidOperationException or System.Net.Sockets.SocketException or OperationCanceledException)
        {
            string? reason;
            if (cancellationToken.IsCancellationRequested)
            {
                reason = exception is OperationCanceledException
                ? REQUESCANCELEDBYCLIENT
                : exception.Message;
            }
            else
            {
                reason = exception is OperationCanceledException
                ? "the request timed out"
                : exception.Message;
            }

            logger.LogWarning(exception,
                "Image proxy returned 404 for article {ArticleId} at redirect hop {Redirect} for host {ImageHost}: {Reason}; trace {TraceId}",
                id, redirect, attemptedUri.Host, reason, traceId);
            return Results.NotFound();
        }
    }

    private static string? GetImageUriValidationError(Uri imageUri)
    {
        if (imageUri.Scheme != Uri.UriSchemeHttps) return $"the scheme '{imageUri.Scheme}' is not https";
        if (imageUri.Port != 443) return $"the port {imageUri.Port} is not 443";
        if (string.IsNullOrEmpty(imageUri.Host)) return "the host is empty";
        if (!string.IsNullOrEmpty(imageUri.UserInfo)) return "the URL contains embedded credentials";
        return null;
    }

    private static void LogImageProxyRejection(ILogger logger, Guid articleId, string traceId, int redirect, Uri? imageUri,
        int statusCode, string reason)
    {
        logger.LogWarning(
            "Image proxy returned {StatusCode} for article {ArticleId} at redirect hop {Redirect}: {Reason}; image host {ImageHost}; scheme {ImageScheme}; port {ImagePort}; credentials present {HasCredentials}; trace {TraceId}",
            statusCode, articleId, redirect, reason, imageUri?.Host, imageUri?.Scheme, imageUri?.Port,
            imageUri is not null && !string.IsNullOrEmpty(imageUri.UserInfo), traceId);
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
public sealed record ExtractPageRequest(string PageUrl);
public sealed record ExtractPageResponse(string PageUrl, string? Title, string? Description, IReadOnlyList<ExtractedImage> Images);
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
