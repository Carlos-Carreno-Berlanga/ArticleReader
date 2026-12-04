using ArticleReader.Application.Articles;
using ArticleReader.Infrastructure.Fetching;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ArticleReader.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddArticleReaderInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ArticleFetcherOptions>()
            .Bind(configuration.GetSection(ArticleFetcherOptions.SectionName))
            .Validate(options => options.TimeoutSeconds is > 0 and <= 60, "Article fetch timeout must be between 1 and 60 seconds.")
            .Validate(options => options.MaximumResponseBytes is >= 1024 and <= 20_000_000, "Article response size must be between 1 KB and 20 MB.")
            .Validate(options => options.MaximumRedirects is >= 0 and <= 10, "Maximum redirects must be between 0 and 10.")
            .ValidateOnStart();

        services.AddHttpClient("article-fetcher", client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(provider =>
            {
                var settings = provider.GetRequiredService<IOptions<ArticleFetcherOptions>>().Value;
                return new SocketsHttpHandler
                {
                    AllowAutoRedirect = false,
                    UseProxy = false,
                    ConnectTimeout = TimeSpan.FromSeconds(settings.TimeoutSeconds),
                    ConnectCallback = SafeHttpArticleFetcher.ConnectToPublicAddressAsync
                };
            });
        services.AddScoped<IArticleFetcher, SafeHttpArticleFetcher>();
#if ENABLE_PLAYWRIGHT
        if (configuration.GetValue<bool>("ArticleFetcher:EnablePlaywright"))
            services.AddScoped<IRenderedArticleFetcher, PlaywrightArticleFetcher>();
#endif
        return services;
    }
}
