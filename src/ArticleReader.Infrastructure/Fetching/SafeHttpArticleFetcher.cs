using System.Net;
using System.Net.Sockets;
using System.Diagnostics;
using ArticleReader.Application.Articles;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArticleReader.Infrastructure.Fetching;

public sealed class SafeHttpArticleFetcher(
    IHttpClientFactory httpClientFactory,
    IOptions<ArticleFetcherOptions> options,
    ILogger<SafeHttpArticleFetcher> logger) : IArticleFetcher
{
    private readonly ArticleFetcherOptions _options = options.Value;

    public async Task<ArticleFetchResult> FetchAsync(Uri uri, CancellationToken cancellationToken)
    {
        ValidateScheme(uri);
        var stopwatch = Stopwatch.StartNew();
        logger.LogInformation("Fetching article from {SourceDomain} with timeout {TimeoutSeconds}s", uri.Host, _options.TimeoutSeconds);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));

        var currentUri = uri;
        using var client = httpClientFactory.CreateClient("article-fetcher");
        try
        {
            var redirectCount = 0;
            while (true)
            {
                await ValidatePublicDestinationAsync(currentUri, timeout.Token);
                using var response = await SendWithRetryAsync(client, currentUri, timeout.Token);
                if (IsRedirect(response.StatusCode))
                {
                    if (redirectCount >= _options.MaximumRedirects || response.Headers.Location is null)
                        throw new HttpRequestException("The remote page redirected too many times or omitted a redirect location.");
                    var previousHost = currentUri.Host;
                    currentUri = new Uri(currentUri, response.Headers.Location);
                    ValidateScheme(currentUri);
                    redirectCount++;
                    logger.LogInformation("Article source redirected with HTTP {StatusCode} from {SourceDomain} to {RedirectDomain} (redirect {RedirectNumber})", (int)response.StatusCode, previousHost, currentUri.Host, redirectCount);
                    continue;
                }

                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                    || (int)response.StatusCode is 402 or 406 or 451)
                {
                    logger.LogWarning("Article source denied access with HTTP {StatusCode} for {SourceDomain} after {ElapsedMilliseconds} ms", (int)response.StatusCode, currentUri.Host, stopwatch.ElapsedMilliseconds);
                    throw new ArticleUnavailableException($"The site declined access (HTTP {(int)response.StatusCode}). ArticleReader does not bypass access controls.", isAccessDenied: true);
                }

                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength is long length && length > _options.MaximumResponseBytes)
                {
                    logger.LogWarning("Article source response exceeded size limit for {SourceDomain}: {ContentLength} bytes; limit is {MaximumResponseBytes}", currentUri.Host, length, _options.MaximumResponseBytes);
                    throw new InvalidDataException("The article page exceeds the configured response size limit.");
                }

                var body = await ReadLimitedAsync(response, currentUri.Host, timeout.Token);
                var contentType = response.Content.Headers.ContentType?.MediaType ?? string.Empty;
                logger.LogInformation("Fetched article response from {SourceDomain}: HTTP {StatusCode}, content type {ContentType}, {ContentLength} bytes, {ElapsedMilliseconds} ms", currentUri.Host, (int)response.StatusCode, contentType, response.Content.Headers.ContentLength, stopwatch.ElapsedMilliseconds);
                return new ArticleFetchResult(currentUri, contentType, body);
            }
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex,"Article fetch timed out for {SourceDomain} after {ElapsedMilliseconds} ms", uri.Host, stopwatch.ElapsedMilliseconds);
            throw new ArticleUnavailableException("The page did not respond before the configured timeout.");
        }
    }

    private async Task<HttpResponseMessage> SendWithRetryAsync(HttpClient client, Uri uri, CancellationToken cancellationToken)
    {
        var attempt = 0;
        while (true)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd(_options.UserAgent);
            request.Headers.Accept.ParseAdd("text/html,application/xhtml+xml,application/rss+xml,application/atom+xml,application/xml;q=0.9,*/*;q=0.1");
            var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            var retryable = response.StatusCode == HttpStatusCode.Forbidden
                || response.StatusCode == (HttpStatusCode)429
                || (int)response.StatusCode is 500 or 502 or 503 or 504;
            if (!retryable || attempt >= 2)
                return response;

            var retryAfter = response.Headers.RetryAfter?.Delta;
            response.Dispose();
            var delay = retryAfter is { } retryDelay && retryDelay <= TimeSpan.FromSeconds(2)
                ? retryDelay
                : TimeSpan.FromMilliseconds(300 * (attempt + 1));
            await Task.Delay(delay, cancellationToken);
            attempt++;
        }
    }

    private static async Task ValidatePublicDestinationAsync(Uri uri, CancellationToken cancellationToken)
    {
        var addresses = await PublicAddressPolicy.ResolveAndValidateAsync(uri.DnsSafeHost, cancellationToken);
        if (addresses.Length == 0)
            throw new InvalidOperationException("The URL host has no public IP addresses.");
    }

    internal static void ValidateScheme(Uri uri)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(uri.UserInfo))
            throw new InvalidOperationException("Only absolute HTTP or HTTPS URLs without embedded credentials are supported.");
        if ((uri.Scheme == "http" && uri.Port != 80) || (uri.Scheme == "https" && uri.Port != 443))
            throw new InvalidOperationException("Only standard HTTP and HTTPS ports are supported.");
    }

    private async Task<string> ReadLimitedAsync(HttpResponseMessage response, string sourceHost, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken);
            if (read == 0) break;
            if (buffer.Length + read > _options.MaximumResponseBytes)
                throw new InvalidDataException("The article page exceeds the configured response size limit.");
            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }

        var charset = response.Content.Headers.ContentType?.CharSet;
        var body = HtmlEncoding.Decode(buffer.ToArray(), charset, out var encodingName);
        logger.LogInformation("Decoded article response from {SourceDomain} using {EncodingName} (declared charset {DeclaredCharset})",
            sourceHost, encodingName, charset);
        var replacementCount = body.Count(character => character == '\uFFFD');
        if (replacementCount > 0)
        {
            logger.LogWarning("Decoded article response from {SourceDomain} contains {ReplacementCharacterCount} replacement characters using {EncodingName} (declared charset {DeclaredCharset}); the source may use a mislabeled or unsupported encoding",
                sourceHost, replacementCount, encodingName, charset);
        }
        return body;
    }

    private static bool IsRedirect(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Redirect or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    internal static async ValueTask<Stream> ConnectToPublicAddressAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var addresses = await PublicAddressPolicy.ResolveAndValidateAsync(context.DnsEndPoint.Host, cancellationToken);
        Exception? lastException = null;
        foreach (var address in addresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception exception) when (exception is SocketException or OperationCanceledException)
            {
                socket.Dispose();
                lastException = exception;
                if (exception is OperationCanceledException) throw;
            }
        }

        throw new HttpRequestException("Could not connect to a validated public IP address.", lastException);
    }
}
