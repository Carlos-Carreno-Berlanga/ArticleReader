using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using ArticleReader.Web.Models;

namespace ArticleReader.Web.Services;

public sealed class ArticleApiClient(HttpClient httpClient)
{
    public string ImageProxyUrl(Guid articleId, string imageUrl) =>
        $"{httpClient.BaseAddress}api/articles/{articleId}/image?url={Uri.EscapeDataString(imageUrl)}";

    public string ProxyImages(Guid articleId, string html) => Regex.Replace(html,
        "(?i)(<img\\b[^>]*?\\bsrc=\")([^\"]+)(\")",
        match => match.Groups[1].Value + ImageProxyUrl(articleId, WebUtility.HtmlDecode(match.Groups[2].Value)) + match.Groups[3].Value);

    public async Task<ArticleModel> SubmitAsync(string url, CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PostAsJsonAsync("api/articles", new SubmitArticleModel(url), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<ArticleModel>(cancellationToken)
            ?? throw new InvalidDataException("The API returned an empty article response.");
    }

    public async Task<ArticlePageModel> GetPageAsync(int page, int pageSize, string? search, CancellationToken cancellationToken = default)
    {
        var uri = $"api/articles?page={page}&pageSize={pageSize}&search={Uri.EscapeDataString(search ?? string.Empty)}";
        return await httpClient.GetFromJsonAsync<ArticlePageModel>(uri, cancellationToken)
            ?? throw new InvalidDataException("The API returned an empty article list.");
    }

    public async Task<IReadOnlyList<ArticleDomainModel>> GetDomainsAsync(CancellationToken cancellationToken = default) =>
        await httpClient.GetFromJsonAsync<ArticleDomainModel[]>("api/articles/domains", cancellationToken)
        ?? throw new InvalidDataException("The API returned an empty domain list.");

    public async Task<ArticlePageModel> GetPageByDomainAsync(string domain, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var uri = $"api/articles/domains/{Uri.EscapeDataString(domain)}?page={page}&pageSize={pageSize}";
        return await httpClient.GetFromJsonAsync<ArticlePageModel>(uri, cancellationToken)
            ?? throw new InvalidDataException("The API returned an empty article list.");
    }

    public async Task<ArticleModel?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync($"api/articles/{id}", cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<ArticleModel>(cancellationToken);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.DeleteAsync($"api/articles/{id}", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task<ArticleModel> RetryAsync(Guid id, CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PostAsync($"api/articles/{id}/extract", content: null, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<ArticleModel>(cancellationToken)
            ?? throw new InvalidDataException("The API returned an empty article response.");
    }

    public async Task<ArticleModel> ImportContentAsync(Guid id, string title, string content, CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PostAsJsonAsync($"api/articles/{id}/import", new ImportArticleContentModel(title, content), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<ArticleModel>(cancellationToken)
            ?? throw new InvalidDataException("The API returned an empty article response.");
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode) return;
        var detail = await response.Content.ReadAsStringAsync(cancellationToken);
        throw new HttpRequestException(
            string.IsNullOrWhiteSpace(detail) ? $"The API returned HTTP {(int)response.StatusCode}." : detail,
            null,
            response.StatusCode);
    }
}
