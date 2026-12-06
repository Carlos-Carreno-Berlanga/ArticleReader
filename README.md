# Article Reader

Article Reader saves publicly accessible or otherwise authorized article content in a local reading library. It does not bypass authentication, subscriptions, or technical access controls. When a source does not expose enough readable content, the submitted link and a clear extraction status are saved instead.

## Requirements

- .NET 10 SDK `10.0.204` or a newer patch in the same `10.0.2xx` feature band (see `global.json`)
- Visual Studio with .NET 10 and Blazor WebAssembly support, or the .NET CLI
- NuGet access for the first package restore
- Aspire CLI 17 for running the AppHost outside Visual Studio; the AppHost uses Aspire 17 packages

The SDK pin works around an MSBuild task-host regression reported with .NET 10 SDK `10.0.3xx` and later, which can prevent Blazor WebAssembly asset generation (`ComputeWasmBuildAssets`, `MSB4216`). Install the .NET 10.0.2xx SDK component from Visual Studio Installer or install SDK `10.0.204` side by side. Keep the project's .NET runtime and NuGet package versions current; the pin selects the SDK build tools only. Microsoft documents SDK `10.0.204` on the [official .NET 10 downloads page](https://dotnet.microsoft.com/en-us/download/dotnet/10.0).

## Run locally

1. Open `ArticleReader.sln` in Visual Studio and restore NuGet packages.
2. Set `ArticleReader.AppHost` as the startup project.
3. Press **F5**. Aspire starts the API and Blazor WebAssembly client. Open the **web** endpoint from the Aspire dashboard if Visual Studio does not open it automatically.

From a terminal, run the AppHost with the Aspire CLI:

```powershell
aspire run --project src/ArticleReader.AppHost/ArticleReader.AppHost.csproj
```

To run without Aspire, start `ArticleReader.Api` and `ArticleReader.Web` together. The client uses `ApiBaseUrl` from `src/ArticleReader.Web/wwwroot/appsettings.json`; the checked in development value points to the API's HTTP profile at `http://localhost:5015/`. Change it if you use different ports. API development CORS is permissive for local use; production origins should be listed under `Cors:AllowedOrigins` in the API configuration.

In development, the API applies EF Core migrations at startup. SQLite uses `Data Source=articlereader.db` by default, stored in the API working directory. Configure another path using `ConnectionStrings:Articles`.

## Troubleshooting article saves

Watch the API console while submitting an article (in Visual Studio, check the API project's **Output** window). Structured logs report the source domain, HTTP status, redirects, fetch duration, extraction method and content size, persistence outcome, and a trace ID for each API request. They deliberately omit full article URLs, query strings, cookies, and article text. A saved article with an extraction warning usually means the source denied access or did not return enough public content; a persistence failure is logged with the article ID and exception details.

If the publisher denies the server request but you can legitimately access and save the text, open the saved article and use **Save text you can access** to import it manually. The app stores it as user-provided text, does not contact the publisher during import, and marks that it did not verify the text. If the article is open in your browser, [the optional bookmarklet instructions](docs/browser-import.md) show how to copy its visible text into the import form without sending browser credentials.

## Database migrations

The initial migration is in `src/ArticleReader.Persistence/Migrations`. For a production deployment, install the EF CLI and apply migrations as an explicit deployment step:

```powershell
dotnet tool install --global dotnet-ef --version 10.0.15
dotnet ef database update --project src/ArticleReader.Persistence --startup-project src/ArticleReader.Api
```

## Tests and builds

```powershell
dotnet test ArticleReader.sln
dotnet build ArticleReader.sln
```

API integration tests use a controlled in-memory HTTP fetcher and isolated SQLite databases. Content extraction unit tests use local HTML fixtures and do not call third-party websites.

## API examples

Submit an article URL:

```http
POST /api/articles
Content-Type: application/json

{"url":"https://example.com/article"}
```

Extract generic page metadata and ranked image candidates without saving an article:

```http
POST /api/extract
Content-Type: application/json

{"pageUrl":"https://example.com/article"}
```

The response contains `pageUrl`, `title`, `description`, and `images`. Each image has a normalized safe URL, a 0–100 relevance score, declared dimensions when present, and an `isHeroImage` flag. Ranking uses page semantics, alt text, image dimensions, and aspect ratio; the extractor does not download image files to inspect them.

List saved articles with pagination and optional search:

```http
GET /api/articles?page=1&pageSize=20&search=climate
```

Other routes include `GET /api/articles/{id}`, `GET /api/articles/by-url?url=...`, `DELETE /api/articles/{id}`, and `POST /api/articles/{id}/extract` to retry extraction. OpenAPI is available at `/openapi/v1.json` in development.

## Architecture

- **Domain** owns article invariants, normalized URLs, extraction state, and extraction attempt history.
- **Application** orchestrates submit, retry, browse, and delete use cases through repository and extractor interfaces.
- **ContentExtraction** contains ordered JSON-LD, RSS, Open Graph, Mozilla Readability, and generic HTML extraction providers using AngleSharp and SmartReader.
- **Infrastructure** fetches remote pages with DNS/IP validation, manually checked redirects, time and size limits, and no forwarded cookies or credentials.
- **Persistence** implements the repository and unit of work with explicit EF Core mappings and SQLite migrations.
- **API** composes the services and exposes the HTTP endpoints.
- **Web** is a standalone Blazor WebAssembly client with separate API response models.
- **AppHost** runs the API and Web projects together through .NET Aspire.

The URL fetcher accepts only HTTP and HTTPS on standard ports, rejects loopback, private, link-local, and reserved IP ranges, and checks every redirect destination. Requests use a dedicated client with automatic redirects and proxy use disabled. It sends only a user-agent and content negotiation headers.

## Optional JavaScript rendering

## Article content storage

Article bodies continue to use the `ExtractedContent` column and API field. The `ContentFormat` field marks content as `SanitizedHtml` or `PlainText`. New HTML extraction stores a strict sanitized fragment containing supported headings, paragraphs, links, lists, quotations, and article images; user supplied text remains plain text. Image URLs and alt text are stored in the fragment instead of downloading image files, which saves database space but means an image can later change or disappear at its publisher. Images use the existing fragment format, so no additional database migration is needed for them; existing saved rows remain readable. The earlier `ContentFormat` migration defaults existing rows to `PlainText`. The reader styles sanitized fragments with its own stylesheet. Links and image URLs are resolved against the source URL and restricted to HTTP or HTTPS. Tracking and clearly decorative images are discarded.

Extraction still uses the existing public page retrieval and access checks. It does not authenticate, bypass subscriptions, or fetch restricted article text.

Playwright is excluded from normal builds. Enable it only when a source requires JavaScript rendering and its access is authorized. The renderer waits up to five seconds for substantial semantic article text rather than using a fixed short delay:

```powershell
dotnet build ArticleReader.sln -p:EnablePlaywright=true
```

Set `ArticleFetcher:EnablePlaywright` to `true` in API configuration and install Chromium using the generated Playwright install script. The renderer uses a fresh browser context and validates HTTP(S) hosts for top-level and subresource requests. It does not reuse your browser profile or login cookies. Keep it disabled when ordinary HTTP extraction is sufficient.

## Configuration example

```json
{
  "ConnectionStrings": {
    "Articles": "Data Source=articlereader.db"
  },
  "ArticleFetcher": {
    "TimeoutSeconds": 15,
    "MaximumResponseBytes": 5000000,
    "MaximumRedirects": 5,
    "UserAgent": "ArticleReader/1.0 (+local reading application)",
    "EnablePlaywright": false
  },
  "Cors": {
    "AllowedOrigins": []
  }
}
```
