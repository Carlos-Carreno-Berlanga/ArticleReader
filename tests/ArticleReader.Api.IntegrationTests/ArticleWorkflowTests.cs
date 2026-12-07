using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using ArticleReader.Api.Endpoints;
using ArticleReader.Application.Articles;
using ArticleReader.Domain.Articles;
using ArticleReader.Infrastructure.Fetching;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace ArticleReader.Api.IntegrationTests;

public sealed class ArticleWorkflowTests : IAsyncLifetime
{
    private readonly ArticleReaderFactory _factory = new();
    private HttpClient _client = null!;

    public Task InitializeAsync()
    {
        _client = _factory.CreateClient();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public void Public_address_policy_rejects_loopback_private_and_link_local_addresses()
    {
        foreach (var address in new[] { "127.0.0.1", "10.0.0.4", "172.20.0.1", "192.168.1.5", "169.254.10.2", "::1", "fc00::1", "fe80::1" })
            PublicAddressPolicy.IsPublic(System.Net.IPAddress.Parse(address)).Should().BeFalse(address);

        PublicAddressPolicy.IsPublic(System.Net.IPAddress.Parse("1.1.1.1")).Should().BeTrue();
        PublicAddressPolicy.IsPublic(System.Net.IPAddress.Parse("2606:4700:4700::1111")).Should().BeTrue();
    }

    [Fact]
    public async Task Submit_retrieve_list_and_delete_article()
    {
        var response = await _client.PostAsJsonAsync("/api/articles", new { Url = "https://example.com/story" });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var article = await response.Content.ReadFromJsonAsync<ArticleDto>();
        article.Should().NotBeNull();
        article!.ExtractionStatus.Should().Be("Succeeded");
        article.ExtractedContent.Should().Contain("sufficiently detailed");

        var fetched = await _client.GetFromJsonAsync<ArticleDto>($"/api/articles/{article.Id}");
        fetched!.Title.Should().Be("Integration article");
        var list = await _client.GetFromJsonAsync<ArticlePageDto>("/api/articles");
        list!.TotalCount.Should().Be(1);

        var delete = await _client.DeleteAsync($"/api/articles/{article.Id}");
        delete.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await _client.GetAsync($"/api/articles/{article.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Extract_endpoint_returns_page_metadata_and_ranked_images()
    {
        _factory.Fetcher.Result = new ArticleFetchResult(new Uri("https://example.com/image-story"), "text/html",
            "<html><head><title>Image story</title><meta name='description' content='A sample description'><meta property='og:image' content='/hero.jpg'><meta property='og:image:width' content='1600'><meta property='og:image:height' content='900'></head><body><article><p>This public article has enough words to validate extraction and return a useful result through the metadata endpoint with meaningful context for a complete readable page.</p><p>The integration fixture keeps the check deterministic while confirming dimensions and hero selection are included in the response object.</p><img src='/hero.jpg' alt='Hero'></article></body></html>");

        var response = await _client.PostAsJsonAsync("/api/extract", new { PageUrl = "https://example.com/image-story" });
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        using var payload = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        payload.RootElement.GetProperty("pageUrl").GetString().Should().Be("https://example.com/image-story");
        payload.RootElement.GetProperty("title").GetString().Should().Be("Image story");
        payload.RootElement.GetProperty("images")[0].GetProperty("isHeroImage").GetBoolean().Should().BeTrue();
        payload.RootElement.GetProperty("images")[0].GetProperty("width").GetInt32().Should().Be(1600);
    }

    [Fact]
    public async Task Duplicate_submission_does_not_create_duplicate_article()
    {
        var first = await _client.PostAsJsonAsync("/api/articles", new { Url = "https://example.com/duplicate" });
        var firstArticle = await first.Content.ReadFromJsonAsync<ArticleDto>();
        var duplicate = await _client.PostAsJsonAsync("/api/articles", new { Url = "https://example.com/duplicate#section" });
        var duplicateArticle = await duplicate.Content.ReadFromJsonAsync<ArticleDto>();

        duplicate.StatusCode.Should().Be(HttpStatusCode.OK);
        duplicateArticle!.Id.Should().Be(firstArticle!.Id);
        duplicateArticle.WasAlreadySaved.Should().BeTrue();
    }

    [Fact]
    public async Task Invalid_scheme_is_rejected()
    {
        var response = await _client.PostAsJsonAsync("/api/articles", new { Url = "file:///etc/passwd" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Retry_runs_extraction_again()
    {
        var saved = await _client.PostAsJsonAsync("/api/articles", new { Url = "https://example.com/retry" });
        var article = await saved.Content.ReadFromJsonAsync<ArticleDto>();

        var response = await _client.PostAsync($"/api/articles/{article!.Id}/extract", content: null);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var retried = await response.Content.ReadFromJsonAsync<ArticleDto>();
        retried!.ExtractionStatus.Should().Be("Succeeded");
    }

    [Fact]
    public async Task Image_proxy_allows_a_public_https_host_outside_the_article_domain()
    {
        var saved = await _client.PostAsJsonAsync("/api/articles", new { Url = "https://example.com/image-proxy" });
        var article = await saved.Content.ReadFromJsonAsync<ArticleDto>();

        var imageUrl = Uri.EscapeDataString("https://1.1.1.1/photo.png");
        var response = await _client.GetAsync($"/api/articles/{article!.Id}/image?url={imageUrl}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
    }

    [Fact]
    public async Task Image_proxy_still_rejects_private_network_hosts()
    {
        var saved = await _client.PostAsJsonAsync("/api/articles", new { Url = "https://example.com/image-proxy-private" });
        var article = await saved.Content.ReadFromJsonAsync<ArticleDto>();

        var imageUrl = Uri.EscapeDataString("https://127.0.0.1/photo.png");
        var response = await _client.GetAsync($"/api/articles/{article!.Id}/image?url={imageUrl}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        _factory.Logs.Entries.Should().Contain(entry =>
            entry.Category == "ArticleReader.Api.Images"
            && entry.Level == LogLevel.Warning
            && entry.Message.Contains("private, local, or reserved", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Image_proxy_logs_a_missing_url_query_parameter()
    {
        var saved = await _client.PostAsJsonAsync("/api/articles", new { Url = "https://example.com/image-proxy-missing-url" });
        var article = await saved.Content.ReadFromJsonAsync<ArticleDto>();

        var response = await _client.GetAsync($"/api/articles/{article!.Id}/image");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _factory.Logs.Entries.Should().Contain(entry =>
            entry.Category == "ArticleReader.Api.Images"
            && entry.Level == LogLevel.Warning
            && entry.Message.Contains("url query parameter is missing", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Image_proxy_logs_the_reason_when_a_redirect_is_rejected()
    {
        _factory.ImageHandler.ResponseFactory = _ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Redirect);
            response.Headers.Location = new Uri("http://1.1.1.1/photo.png");
            return response;
        };

        var saved = await _client.PostAsJsonAsync("/api/articles", new { Url = "https://example.com/image-proxy-redirect" });
        var article = await saved.Content.ReadFromJsonAsync<ArticleDto>();

        var imageUrl = Uri.EscapeDataString("https://1.1.1.1/photo.png");
        var response = await _client.GetAsync($"/api/articles/{article!.Id}/image?url={imageUrl}");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _factory.Logs.Entries.Should().Contain(entry =>
            entry.Category == "ArticleReader.Api.Images"
            && entry.Level == LogLevel.Warning
            && entry.Message.Contains("redirect hop 1", StringComparison.OrdinalIgnoreCase)
            && entry.Message.Contains("scheme 'http' is not https", StringComparison.OrdinalIgnoreCase)
            && entry.Message.Contains("1.1.1.1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Unavailable_content_is_persisted_with_explanation()
    {
        _factory.Fetcher.Result = new ArticleFetchResult(new Uri("https://example.com/private"), "text/html", "<html><body><p>Brief teaser.</p></body></html>");
        var response = await _client.PostAsJsonAsync("/api/articles", new { Url = "https://example.com/private" });

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var article = await response.Content.ReadFromJsonAsync<ArticleDto>();
        article!.ExtractionStatus.Should().Be("Failed");
        article.ExtractionError.Should().NotBeNullOrWhiteSpace();
    }

    private sealed class ArticleReaderFactory : WebApplicationFactory<Program>
    {
        private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"article-reader-{Guid.NewGuid():N}.db");
        public TestArticleFetcher Fetcher { get; } = new();
        public TestImageHandler ImageHandler { get; } = new();
        public TestLoggerProvider Logs { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:Articles", $"Data Source={_databasePath};Pooling=False");
            builder.ConfigureTestServices(services =>
            {
                services.AddLogging(logging =>
                {
                    logging.ClearProviders();
                    logging.AddProvider(Logs);
                    logging.SetMinimumLevel(LogLevel.Warning);
                });
                services.RemoveAll<IArticleFetcher>();
                services.AddSingleton<IArticleFetcher>(Fetcher);
                services.AddHttpClient("article-fetcher")
                    .ConfigurePrimaryHttpMessageHandler(() => ImageHandler);
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing && File.Exists(_databasePath)) File.Delete(_databasePath);
        }
    }

    private sealed class TestArticleFetcher : IArticleFetcher
    {
        public ArticleFetchResult Result { get; set; } = new(
            new Uri("https://example.com/story"), "text/html",
            "<html><head><title>Integration article</title></head><body><article><h1>Integration article</h1><p>This is a sufficiently detailed and publicly readable article body used for integration testing without contacting any external website. It has enough useful words to pass the article quality threshold and validate our complete HTTP workflow.</p><p>The local fixture gives repeatable extraction behavior while the test uses an isolated SQLite database.</p></article></body></html>");

        public Task<ArticleFetchResult> FetchAsync(Uri uri, CancellationToken cancellationToken) => Task.FromResult(Result with { FinalUri = uri });
    }

    private sealed class TestImageHandler : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage>? ResponseFactory { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (ResponseFactory is not null)
                return Task.FromResult(ResponseFactory(request));

            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent([0x89, 0x50, 0x4E, 0x47])
            };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            return Task.FromResult(response);
        }
    }

    private sealed class TestLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<LogRecord> _entries = new();
        public IReadOnlyList<LogRecord> Entries => _entries.ToArray();
        public ILogger CreateLogger(string categoryName) => new TestLogger(categoryName, _entries);
        public void Dispose() { }
    }

    private sealed record LogRecord(string Category, LogLevel Level, string Message);

    private sealed class TestLogger(string categoryName, ConcurrentQueue<LogRecord> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            entries.Enqueue(new LogRecord(categoryName, logLevel, formatter(state, exception)));
    }
}
