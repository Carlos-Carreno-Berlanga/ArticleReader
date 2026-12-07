using ArticleReader.Application.Articles;
using AngleSharp.Html.Parser;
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

        var warnings = new List<string>();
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
            if (exception.IsAccessDenied)
            {
                var publisherFeedResult = await TryPublisherRootFeedFallbackAsync(uri, warnings, cancellationToken);
                if (publisherFeedResult is not null)
                {
                    logger.LogInformation("Publisher-declared feed fallback succeeded after article access was denied for {SourceDomain}", uri.Host);
                    return publisherFeedResult with { Warnings = warnings.Concat(publisherFeedResult.Warnings).Distinct().ToArray() };
                }
            }

            return Failure(exception.Message, true, warnings);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Direct article retrieval failed for {SourceDomain}; trying configured browser retrieval", uri.Host);
            if (_renderedFetcher is null)
                return Failure("The page could not be retrieved. Check the URL and try again.");

            try
            {
                page = await _renderedFetcher.FetchRenderedAsync(uri, cancellationToken);
                var renderedResult = TryExtract(page, warnings, out var renderedContentFound);
                if (renderedResult is not null)
                {
                    logger.LogInformation("Browser retrieval fallback succeeded for {SourceDomain} using {ExtractionMethod}", page.FinalUri.Host, renderedResult.ExtractionMethod);
                    return renderedResult with { Warnings = warnings.Concat(renderedResult.Warnings).Distinct().ToArray() };
                }

                logger.LogWarning("Browser retrieval fallback returned no complete article for {SourceDomain}; found text: {FoundText}", uri.Host, renderedContentFound);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (ArticleUnavailableException denied)
            {
                logger.LogWarning("Browser retrieval fallback was unavailable for {SourceDomain}: {FailureType}", uri.Host, denied.GetType().Name);
                return Failure(denied.Message, true, warnings);
            }
            catch (Exception renderedException)
            {
                logger.LogWarning(renderedException, "Browser retrieval fallback failed for {SourceDomain}", uri.Host);
            }

            return Failure("The page could not be retrieved by the available methods. Check the URL and try again.", false, warnings);
        }

        var result = TryExtract(page, warnings, out var foundContent);
        if (result is not null)
        {
            logger.LogInformation("Article extraction succeeded for {SourceDomain} using {ExtractionMethod}; {WordCount} words, {ImageCount} inline images, {WarningCount} warnings", page.FinalUri.Host, result.ExtractionMethod, HtmlContent.WordCount(result.MainContent ?? string.Empty), CountInlineImages(result.MainContent), result.Warnings.Count);
            return result;
        }

        var feedResult = await TryPublisherFeedFallbackAsync(page, uri, warnings, cancellationToken);
        foundContent |= feedResult.FoundContent;
        if (feedResult.Result is not null)
        {
            logger.LogInformation("Publisher-declared feed fallback succeeded for {SourceDomain}; {WordCount} words", uri.Host, HtmlContent.WordCount(feedResult.Result.MainContent ?? string.Empty));
            return feedResult.Result with { Warnings = warnings.Concat(feedResult.Result.Warnings).Distinct().ToArray() };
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
                    logger.LogInformation("Rendered article extraction succeeded for {SourceDomain} using {ExtractionMethod}; {WordCount} words, {ImageCount} inline images, {WarningCount} warnings", page.FinalUri.Host, result.ExtractionMethod, HtmlContent.WordCount(result.MainContent ?? string.Empty), CountInlineImages(result.MainContent), result.Warnings.Count);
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

    private async Task<(ArticleExtractionResult? Result, bool FoundContent)> TryPublisherFeedFallbackAsync(
        ArticleFetchResult page,
        Uri articleUri,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        if (!page.ContentType.Contains("html", StringComparison.OrdinalIgnoreCase))
            return (null, false);

        var document = new HtmlParser().ParseDocument(page.Body);
        var feedUris = document.QuerySelectorAll("link[rel~='alternate'][href][type]")
            .Where(link =>
            {
                var type = link.GetAttribute("type") ?? string.Empty;
                return type.Contains("rss", StringComparison.OrdinalIgnoreCase)
                    || type.Contains("atom", StringComparison.OrdinalIgnoreCase);
            })
            .Select(link => Uri.TryCreate(page.FinalUri, link.GetAttribute("href"), out var feedUri) ? feedUri : null)
            .Where(feedUri => feedUri is not null
                && feedUri.Scheme is "http" or "https"
                && (IsPublisherHost(page.FinalUri.Host, feedUri.Host)
                    || IsPublisherHost(articleUri.Host, feedUri.Host)))
            .Cast<Uri>()
            .DistinctBy(feedUri => feedUri.AbsoluteUri, StringComparer.OrdinalIgnoreCase)
            .Take(3)
            .ToArray();

        if (feedUris.Length == 0)
            return (null, false);

        var rssProvider = _providers.OfType<RssArticleExtractor>().FirstOrDefault() ?? new RssArticleExtractor();
        var foundContent = false;
        foreach (var feedUri in feedUris)
        {
            try
            {
                var feed = await fetcher.FetchAsync(feedUri, cancellationToken);
                if (!rssProvider.CanHandle(feed.ContentType, feed.Body))
                    continue;

                var candidate = rssProvider.Extract(feed.Body, feed.FinalUri, articleUri);
                if (candidate is null)
                    continue;
                foundContent |= !string.IsNullOrWhiteSpace(candidate.MainContent);
                if (!candidate.Success || string.IsNullOrWhiteSpace(candidate.MainContent))
                    continue;

                var wordCount = HtmlContent.WordCount(candidate.MainContent);
                if (candidate.MainContent.Length < 160 || wordCount < 25)
                {
                    warnings.Add($"The publisher feed contained only a short summary ({wordCount} words).");
                    continue;
                }

                return (candidate, foundContent);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (ArticleUnavailableException exception)
            {
                warnings.Add($"A publisher-declared feed was unavailable: {exception.Message}");
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Publisher-declared feed could not be fetched from {FeedDomain}", feedUri.Host);
                warnings.Add("A publisher-declared feed could not be retrieved.");
            }
        }

        return (null, foundContent);
    }

    private async Task<ArticleExtractionResult?> TryPublisherRootFeedFallbackAsync(
        Uri articleUri,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        var rootUri = new UriBuilder(articleUri.Scheme, articleUri.Host, articleUri.Port, "/").Uri;
        try
        {
            var homepage = await fetcher.FetchAsync(rootUri, cancellationToken);
            var fallback = await TryPublisherFeedFallbackAsync(homepage, articleUri, warnings, cancellationToken);
            return fallback.Result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogInformation("Publisher homepage feed discovery was unavailable for {SourceDomain}: {FailureType}", articleUri.Host, exception.GetType().Name);
            warnings.Add("The publisher homepage could not be checked for a public RSS or Atom feed.");
            return null;
        }
    }

    private static bool IsPublisherHost(string articleHost, string feedHost) =>
        articleHost.Equals(feedHost, StringComparison.OrdinalIgnoreCase)
        || feedHost.EndsWith($".{articleHost}", StringComparison.OrdinalIgnoreCase)
        || articleHost.EndsWith($".{feedHost}", StringComparison.OrdinalIgnoreCase);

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

                var images = ImageMetadataExtractor.Extract(page.Body, page.FinalUri, candidate.FeaturedImageUrl);
                return candidate with
                {
                    Warnings = warnings.Concat(candidate.Warnings).Distinct().ToArray(),
                    FeaturedImageUrl = candidate.FeaturedImageUrl ?? images.FirstOrDefault(image => image.IsHeroImage)?.Url,
                    Images = images
                };
            }

            warnings.AddRange(candidate.Warnings);
            if (!string.IsNullOrWhiteSpace(candidate.Error)) warnings.Add(candidate.Error);
        }

        return null;
    }

    private static ArticleExtractionResult Failure(string error, bool unavailable = false, IReadOnlyList<string>? warnings = null) =>
        new(false, null, null, null, null, null, null, null, null, warnings ?? [], error, unavailable);

    private static int CountInlineImages(string? markup)
    {
        if (string.IsNullOrWhiteSpace(markup)) return 0;
        var document = new HtmlParser().ParseDocument($"<body>{markup}</body>");
        return document.QuerySelectorAll("img").Length;
    }
}
