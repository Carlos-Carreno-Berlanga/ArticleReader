using Aspire.Hosting;

var builder = DistributedApplication.CreateBuilder(args);

builder.AddDotnetProject("api", "../ArticleReader.Api/ArticleReader.Api.csproj", options => options.LaunchProfileName = "http");
builder.AddDotnetProject("web", "../ArticleReader.Web/ArticleReader.Web.csproj", options => options.LaunchProfileName = "http");

await builder.Build().RunAsync();
