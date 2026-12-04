using ArticleReader.Application.Articles;
using ArticleReader.ContentExtraction.Extraction;
using Microsoft.Extensions.DependencyInjection;

namespace ArticleReader.ContentExtraction;

public static class DependencyInjection
{
    public static IServiceCollection AddArticleReaderContentExtraction(this IServiceCollection services)
    {
        services.AddSingleton<IArticleExtractionProvider, JsonLdArticleExtractor>();
        services.AddSingleton<IArticleExtractionProvider, RssArticleExtractor>();
        services.AddSingleton<IArticleExtractionProvider, OpenGraphArticleExtractor>();
        services.AddSingleton<IArticleExtractionProvider, ReadabilityArticleExtractor>();
        services.AddSingleton<IArticleExtractionProvider, GenericHtmlArticleExtractor>();
        services.AddScoped<IArticleExtractor, ArticleExtractionEngine>();
        return services;
    }
}
