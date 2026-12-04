using ArticleReader.Api;
using ArticleReader.Api.Endpoints;
using ArticleReader.Application;
using ArticleReader.ContentExtraction;
using ArticleReader.Infrastructure;
using ArticleReader.Persistence;
using ArticleReader.Persistence.Articles;
using Microsoft.EntityFrameworkCore;
using System.Diagnostics;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ArticleReaderExceptionHandler>();
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
{
    var origins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>();
    if (builder.Environment.IsDevelopment())
        policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod();
    else if (origins is { Length: > 0 })
        policy.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod();
}));
builder.Services.AddArticleReaderApplication();
builder.Services.AddArticleReaderInfrastructure(builder.Configuration);
builder.Services.AddArticleReaderContentExtraction();
builder.Services.AddArticleReaderPersistence(builder.Configuration);

var app = builder.Build();

var requestLogger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("ArticleReader.Api.Requests");
app.Use(async (context, next) =>
{
    var stopwatch = Stopwatch.StartNew();
    try
    {
        await next(context);
    }
    finally
    {
        requestLogger.LogInformation("HTTP {Method} {Path} responded {StatusCode} in {ElapsedMilliseconds} ms; trace {TraceId}",
            context.Request.Method, context.Request.Path, context.Response.StatusCode, stopwatch.ElapsedMilliseconds, context.TraceIdentifier);
    }
});
app.UseExceptionHandler();
app.UseCors();
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<ArticleDbContext>().Database.MigrateAsync();
}

app.MapArticleEndpoints();
await app.RunAsync();

public partial class Program { }
