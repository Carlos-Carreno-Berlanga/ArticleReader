using System.Net;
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

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:Articles", $"Data Source={_databasePath};Pooling=False");
            builder.ConfigureTestServices(services =>
            {
                services.AddLogging(logging =>
                {
                    logging.ClearProviders();
                });
                services.RemoveAll<IArticleFetcher>();
                services.AddSingleton<IArticleFetcher>(Fetcher);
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
}
