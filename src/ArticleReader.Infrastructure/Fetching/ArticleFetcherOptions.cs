namespace ArticleReader.Infrastructure.Fetching;

public sealed class ArticleFetcherOptions
{
    public const string SectionName = "ArticleFetcher";
    public int TimeoutSeconds { get; set; } = 15;
    public int MaximumResponseBytes { get; set; } = 5_000_000;
    public int MaximumRedirects { get; set; } = 5;
    public string UserAgent { get; set; } = "ArticleReader/1.0 (+local reading application)";
}
