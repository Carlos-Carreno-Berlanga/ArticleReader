using ArticleReader.Application.Articles;
using ArticleReader.Persistence.Articles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ArticleReader.Persistence;

public static class DependencyInjection
{
    public static IServiceCollection AddArticleReaderPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Articles") ?? "Data Source=articlereader.db";
        services.AddDbContext<ArticleDbContext>(options => options.UseSqlite(connectionString));
        services.AddScoped<ArticleRepository>();
        services.AddScoped<IArticleRepository>(provider => provider.GetRequiredService<ArticleRepository>());
        services.AddScoped<IUnitOfWork>(provider => provider.GetRequiredService<ArticleDbContext>());
        return services;
    }
}
