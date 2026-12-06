using ArticleReader.Application.Articles;
using ArticleReader.ContentExtraction;
using ArticleReader.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArticleReader.Api.IntegrationTests;

public sealed class LiveArticleExtractionTests
{
    private const string ArticleUrl = "https://elpais.com/clima-y-medio-ambiente/2026-12-04/la-audiencia-de-sevilla-archiva-el-caso-contra-la-casa-de-alba-por-los-pozos-irregulares-junto-a-donana.html";

    [LiveIntegrationFact]
    public async Task ElPais_article_extracts_title_description_content_and_hero_image()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ArticleFetcher:TimeoutSeconds"] = "30",
            ["ArticleFetcher:MaximumResponseBytes"] = "10000000",
            ["ArticleFetcher:MaximumRedirects"] = "5",
            ["ArticleFetcher:UserAgent"] = "ArticleReaderIntegrationTest/1.0"
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Warning));
        services.AddArticleReaderInfrastructure(configuration);
        services.AddArticleReaderContentExtraction();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var extractor = scope.ServiceProvider.GetRequiredService<IArticleExtractor>();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var result = await extractor.ExtractAsync(ArticleUrl, timeout.Token);

        result.Success.Should().BeTrue(result.Error);
        result.Title.Should().Contain("La Audiencia de Sevilla");
        result.Description.Should().NotBeNullOrWhiteSpace();
        result.MainContent.Should().NotBeNullOrWhiteSpace();
        result.Images.Should().NotBeNullOrEmpty();
        result.Images!.Should().ContainSingle(image => image.IsHeroImage);
        foreach (var image in result.Images)
        {
            Uri.TryCreate(image.Url, UriKind.Absolute, out var imageUri).Should().BeTrue();
            imageUri!.Scheme.Should().Match("http*");
        }
    }
}

public sealed class LiveIntegrationFactAttribute : FactAttribute
{
    public LiveIntegrationFactAttribute()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("ARTICLE_READER_LIVE_TESTS"), "1", StringComparison.Ordinal))
            Skip = "Set ARTICLE_READER_LIVE_TESTS=1 to run live publisher integration tests.";
    }
}
