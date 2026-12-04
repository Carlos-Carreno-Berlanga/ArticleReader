using ArticleReader.Application.Articles;
using Microsoft.Extensions.DependencyInjection;

namespace ArticleReader.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddArticleReaderApplication(this IServiceCollection services)
    {
        services.AddScoped<ArticleService>();
        return services;
    }
}
