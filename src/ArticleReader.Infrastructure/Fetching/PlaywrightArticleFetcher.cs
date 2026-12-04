#if ENABLE_PLAYWRIGHT
using System.Text;
using ArticleReader.Application.Articles;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;

namespace ArticleReader.Infrastructure.Fetching;

public sealed class PlaywrightArticleFetcher(
    IOptions<ArticleFetcherOptions> options,
    IArticleFetcher safeFetcher,
    ILogger<PlaywrightArticleFetcher> logger) : IRenderedArticleFetcher
{
    private readonly ArticleFetcherOptions _options = options.Value;

    public async Task<ArticleFetchResult> FetchRenderedAsync(Uri uri, CancellationToken cancellationToken)
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });
        var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            ServiceWorkers = ServiceWorkerPolicy.Block,
            IgnoreHTTPSErrors = false
        });
        try
        {
            var page = await context.NewPageAsync();
            await page.AddInitScriptAsync("""
                Object.defineProperty(window, 'RTCPeerConnection', { value: undefined, configurable: false });
                Object.defineProperty(window, 'webkitRTCPeerConnection', { value: undefined, configurable: false });
                Object.defineProperty(window, 'WebTransport', { value: undefined, configurable: false });
                """);
            await context.RouteWebSocketAsync("**/*", socket => socket.CloseAsync(new WebSocketRouteCloseOptions
            {
                Code = 1000,
                Reason = "WebSocket access is disabled during article rendering."
            }));

            ArticleUnavailableException? accessDenied = null;
            var requestCount = 0;
            await context.RouteAsync("**/*", async route =>
            {
                var resourceType = route.Request.ResourceType;
                if (Interlocked.Increment(ref requestCount) > 50
                    || resourceType is not ("document" or "script" or "stylesheet" or "xhr" or "fetch")
                    || !Uri.TryCreate(route.Request.Url, UriKind.Absolute, out var requestUri)
                    || requestUri.Scheme is not ("http" or "https")
                    || (requestUri.Scheme == "http" && requestUri.Port != 80)
                    || (requestUri.Scheme == "https" && requestUri.Port != 443)
                    || !string.IsNullOrEmpty(requestUri.UserInfo))
                {
                    await route.AbortAsync();
                    return;
                }

                try
                {
                    var fetched = await safeFetcher.FetchAsync(requestUri, cancellationToken);
                    if (fetched.FinalUri != requestUri)
                    {
                        await route.FulfillAsync(new RouteFulfillOptions
                        {
                            Status = 302,
                            Headers = new Dictionary<string, string> { ["location"] = fetched.FinalUri.AbsoluteUri }
                        });
                        return;
                    }

                    await route.FulfillAsync(new RouteFulfillOptions
                    {
                        Status = 200,
                        ContentType = fetched.ContentType,
                        Body = fetched.Body
                    });
                }
                catch (ArticleUnavailableException exception)
                {
                    accessDenied = exception;
                    await route.AbortAsync();
                }
                catch
                {
                    logger.LogWarning("Blocked a page resource that could not be fetched safely from {SourceDomain}", requestUri.Host);
                    await route.AbortAsync();
                }
            });

            IResponse? response;
            try
            {
                response = await page.GotoAsync(uri.AbsoluteUri, new PageGotoOptions
                {
                    WaitUntil = WaitUntilState.DOMContentLoaded,
                    Timeout = _options.TimeoutSeconds * 1000
                });
            }
            catch (PlaywrightException) when (accessDenied is not null)
            {
                throw accessDenied;
            }

            if (accessDenied is not null)
                throw accessDenied;

            if (response?.Status is 401 or 403 or 402 or 451)
                throw new ArticleUnavailableException($"The site declined access (HTTP {response.Status}). ArticleReader does not bypass access controls.");
            if (response is not null && response.Status >= 400)
                throw new HttpRequestException($"The site returned HTTP {response.Status}.");

            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await page.WaitForFunctionAsync(
                    """() => { const root = document.querySelector('[itemprop="articleBody"], article, main, [role="main"]'); return !!root && (root.innerText || '').trim().length >= 500; }""",
                    null,
                    new PageWaitForFunctionOptions { Timeout = Math.Min(_options.TimeoutSeconds * 1000, 5000) });
            }
            catch (PlaywrightException)
            {
                // Some pages do not expose a semantic article node. Extract the current DOM
                // after the bounded wait and let the normal providers decide if it is usable.
                logger.LogDebug("No substantial semantic article node appeared before the render wait elapsed for {SourceDomain}", uri.Host);
            }

            cancellationToken.ThrowIfCancellationRequested();
            var finalUri = Uri.TryCreate(page.Url, UriKind.Absolute, out var final) ? final : uri;
            var html = await page.ContentAsync();
            if (Encoding.UTF8.GetByteCount(html) > _options.MaximumResponseBytes)
                throw new InvalidDataException("The rendered page exceeds the configured response size limit.");

            return new ArticleFetchResult(finalUri, response?.Headers.GetValueOrDefault("content-type") ?? "text/html", html);
        }
        finally
        {
            await context.CloseAsync();
        }
    }
}
#endif
