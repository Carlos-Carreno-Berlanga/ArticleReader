using System.Net;
using System.Net.Http.Headers;
using System.Text;
using ArticleReader.Infrastructure.Fetching;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ArticleReader.Api.IntegrationTests;

public sealed class HtmlEncodingTests
{
    static HtmlEncodingTests()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    [Fact]
    public async Task Fetcher_uses_windows_1252_charset_from_http_header()
    {
        var encoding = Encoding.GetEncoding(1252);
        const string html = "<html><body><p>Café — niño “quoted”</p></body></html>";
        var fetcher = CreateFetcher(encoding.GetBytes(html), "text/html; charset=windows-1252");

        var result = await fetcher.FetchAsync(new Uri("https://1.1.1.1/story"), CancellationToken.None);

        result.Body.Should().Contain("Café — niño “quoted”");
    }

    [Fact]
    public async Task Fetcher_uses_meta_charset_when_http_header_omits_it()
    {
        var encoding = Encoding.GetEncoding(1252);
        const string html = "<html><head><meta charset=\"windows-1252\"></head><body><p>Café — niño</p></body></html>";
        var fetcher = CreateFetcher(encoding.GetBytes(html), "text/html");

        var result = await fetcher.FetchAsync(new Uri("https://1.1.1.1/story"), CancellationToken.None);

        result.Body.Should().Contain("Café — niño");
    }

    [Fact]
    public async Task Fetcher_treats_iso_8859_1_as_windows_1252()
    {
        var encoding = Encoding.GetEncoding(1252);
        const string html = "<html><body><p>“Quoted” — café</p></body></html>";
        var fetcher = CreateFetcher(encoding.GetBytes(html), "text/html; charset=iso-8859-1");

        var result = await fetcher.FetchAsync(new Uri("https://1.1.1.1/story"), CancellationToken.None);

        result.Body.Should().Contain("“Quoted” — café");
    }

    [Fact]
    public async Task Fetcher_falls_back_to_utf8_for_an_unknown_charset()
    {
        const string html = "<html><body><p>Café — niño</p></body></html>";
        var fetcher = CreateFetcher(Encoding.UTF8.GetBytes(html), "text/html; charset=not-a-real-charset");

        var result = await fetcher.FetchAsync(new Uri("https://1.1.1.1/story"), CancellationToken.None);

        result.Body.Should().Contain("Café — niño");
    }

    [Fact]
    public async Task Fetcher_skips_utf8_bom()
    {
        const string html = "<html><body><p>Café — niño</p></body></html>";
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(html)).ToArray();
        var fetcher = CreateFetcher(bytes, "text/html");

        var result = await fetcher.FetchAsync(new Uri("https://1.1.1.1/story"), CancellationToken.None);

        result.Body.Should().StartWith("<html>").And.Contain("Café — niño");
    }

    private static SafeHttpArticleFetcher CreateFetcher(byte[] body, string contentType)
    {
        var client = new HttpClient(new StubHandler(body, contentType));
        return new SafeHttpArticleFetcher(
            new StubHttpClientFactory(client),
            Options.Create(new ArticleFetcherOptions()),
            NullLogger<SafeHttpArticleFetcher>.Instance);
    }

    private sealed class StubHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class StubHandler(byte[] body, string contentType) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(body)
            };
            response.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
            return Task.FromResult(response);
        }
    }
}
