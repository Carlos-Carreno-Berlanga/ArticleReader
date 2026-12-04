using ArticleReader.Application.Articles;
using Microsoft.Extensions.Logging;

namespace ArticleReader.ContentExtraction.Extraction;

public sealed class ArticleExtractionEngine(
    IArticleFetcher fetcher,
    IEnumerable<IArticleExtractionProvider> providers,
    IEnumerable<IRenderedArticleFetcher> renderedFetchers,
    ILogger<ArticleExtractionEngine> logger) : IArticleExtractor
{
    private readonly IArticleExtractionProvider[] _providers = providers.OrderBy(provider => provider.Priority).ToArray();
    private readonly IRenderedArticleFetcher? _renderedFetcher = renderedFetchers.FirstOrDefault();

    public async Task<ArticleExtractionResult> ExtractAsync(string url, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return Failure("The submitted URL is invalid.");

        ArticleFetchResult page;
        try
        {
            page = await fetcher.FetchAsync(uri, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ArticleUnavailableException exception)
        {
            logger.LogWarning("Article retrieval was unavailable for {SourceDomain}: {FailureType}", uri.Host, exception.GetType().Name);
            return Failure(exception.Message, true);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Unable to fetch article from source {SourceDomain}", uri.Host);
            return Failure("The page could not be retrieved. Check the URL and try again.");
        }

        var warnings = new List<string>();
        var result = TryExtract(page, warnings, out var foundContent);
        if (result is not null)
        {
            logger.LogInformation("Article extraction succeeded for {SourceDomain} using {ExtractionMethod}; {WordCount} words, {WarningCount} warnings", page.FinalUri.Host, result.ExtractionMethod, HtmlContent.WordCount(result.MainContent ?? string.Empty), result.Warnings.Count);
            return result;
        }

        if (_renderedFetcher is not null)
        {
            try
            {
                page = await _renderedFetcher.FetchRenderedAsync(uri, cancellationToken);
                result = TryExtract(page, warnings, out var renderedContentFound);
                foundContent |= renderedContentFound;
                if (result is not null)
                {
                    logger.LogInformation("Rendered article extraction succeeded for {SourceDomain} using {ExtractionMethod}; {WordCount} words, {WarningCount} warnings", page.FinalUri.Host, result.ExtractionMethod, HtmlContent.WordCount(result.MainContent ?? string.Empty), result.Warnings.Count);
                    return result with { Warnings = warnings.Concat(result.Warnings).Distinct().ToArray() };
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (ArticleUnavailableException exception) { return Failure(exception.Message, true, warnings); }
            catch (Exception exception) { logger.LogWarning(exception, "Browser rendering did not complete for source {SourceDomain}", uri.Host); }
        }

        var message = !foundContent
            ? "No readable article content was found. The page may require authentication or a subscription, or may not contain an article."
            : "Only a small amount of article text was publicly available; it was not saved as a complete article.";
        logger.LogWarning("Article extraction found no usable content for {SourceDomain}; found text: {FoundText}, warning count: {WarningCount}, content type: {ContentType}", uri.Host, foundContent, warnings.Count, page.ContentType);
        return Failure(message, false, warnings);
    }

    private ArticleExtractionResult? TryExtract(ArticleFetchResult page, List<string> warnings, out bool foundContent)
    {
        foundContent = false;
        foreach (var provider in _providers)
        {
            if (!provider.CanHandle(page.ContentType, page.Body)) continue;
            ArticleExtractionResult? candidate;
            try { candidate = provider.Extract(page.Body, page.FinalUri); }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Provider {ProviderName} could not parse content from {SourceDomain}; failure type {FailureType}", provider.Name, page.FinalUri.Host, exception.GetType().Name);
                warnings.Add($"{provider.Name} provider could not parse the page.");
                continue;
            }
            if (candidate is null) continue;
            if (!string.IsNullOrWhiteSpace(candidate.MainContent)) foundContent = true;
            if (candidate.Success && !string.IsNullOrWhiteSpace(candidate.MainContent))
            {
                var normalized = HtmlContent.Normalize(candidate.MainContent);
                if (normalized.Length < 160 || HtmlContent.WordCount(normalized) < 25)
                {
                    warnings.Add($"{provider.Name} found unusually short article text ({HtmlContent.WordCount(normalized)} words).");
                    continue;
                }

                return candidate with { Warnings = warnings.Concat(candidate.Warnings).Distinct().ToArray() };
            }

            warnings.AddRange(candidate.Warnings);
            if (!string.IsNullOrWhiteSpace(candidate.Error)) warnings.Add(candidate.Error);
        }

        return null;
    }

    private static ArticleExtractionResult Failure(string error, bool unavailable = false, IReadOnlyList<string>? warnings = null) =>
        new(false, null, null, null, null, null, null, null, null, warnings ?? [], error, unavailable);
}
