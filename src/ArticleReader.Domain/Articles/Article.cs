namespace ArticleReader.Domain.Articles;

public sealed class Article
{
    private readonly List<ExtractionAttempt> _extractionAttempts = [];

    private Article() { }

    private Article(ArticleUrl url, DateTimeOffset now)
    {
        Id = Guid.NewGuid();
        OriginalUrl = url.Original;
        NormalizedUrl = url.Normalized;
        SourceDomain = url.SourceDomain;
        CreatedAt = now;
        UpdatedAt = now;
        ExtractionStatus = ExtractionStatus.Pending;
    }

    public Guid Id { get; private set; }
    public string OriginalUrl { get; private set; } = string.Empty;
    public string NormalizedUrl { get; private set; } = string.Empty;
    public string Title { get; private set; } = string.Empty;
    public string? Author { get; private set; }
    public string? Description { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }
    public string? ExtractedContent { get; private set; }
    public string ContentFormat { get; private set; } = "PlainText";
    public string? FeaturedImageUrl { get; private set; }
    public string SourceDomain { get; private set; } = string.Empty;
    public ExtractionStatus ExtractionStatus { get; private set; }
    public string? ExtractionError { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public IReadOnlyCollection<ExtractionAttempt> ExtractionAttempts => _extractionAttempts.AsReadOnly();

    public static Article Create(string originalUrl, DateTimeOffset? now = null) =>
        new(ArticleUrl.Parse(originalUrl), now ?? DateTimeOffset.UtcNow);

    public ExtractionAttempt BeginExtraction(DateTimeOffset? now = null)
    {
        if (ExtractionStatus == ExtractionStatus.Extracting)
            throw new InvalidOperationException("An extraction is already in progress.");

        var attempt = new ExtractionAttempt(Id, now ?? DateTimeOffset.UtcNow);
        _extractionAttempts.Add(attempt);
        ExtractionStatus = ExtractionStatus.Extracting;
        ExtractionError = null;
        UpdatedAt = attempt.StartedAt;
        return attempt;
    }

    public void CompleteExtraction(ExtractionAttempt attempt, ArticleExtractionData data, DateTimeOffset? now = null)
    {
        EnsureActiveAttempt(attempt);
        ArgumentNullException.ThrowIfNull(data);
        if (string.IsNullOrWhiteSpace(data.MainContent))
            throw new ArgumentException("Extracted article content cannot be empty.", nameof(data));

        Title = string.IsNullOrWhiteSpace(data.Title) ? SourceDomain : data.Title.Trim();
        Author = Normalize(data.Author);
        Description = Normalize(data.Description);
        PublishedAt = data.PublishedAt;
        ExtractedContent = data.MainContent.Trim();
        ContentFormat = data.ContentFormat;
        FeaturedImageUrl = Normalize(data.FeaturedImageUrl);
        ExtractionError = null;
        ExtractionStatus = ExtractionStatus.Succeeded;
        var completedAt = now ?? DateTimeOffset.UtcNow;
        attempt.Complete(ExtractionStatus.Succeeded, data.ExtractionMethod, null, string.Join("\n", data.Warnings), completedAt);
        UpdatedAt = completedAt;
    }

    public void FailExtraction(ExtractionAttempt attempt, string error, bool unavailable = false, DateTimeOffset? now = null)
    {
        EnsureActiveAttempt(attempt);
        if (string.IsNullOrWhiteSpace(error))
            throw new ArgumentException("An extraction error explanation is required.", nameof(error));

        var completedAt = now ?? DateTimeOffset.UtcNow;
        ExtractionError = error.Trim();
        ExtractionStatus = unavailable ? ExtractionStatus.Unavailable : ExtractionStatus.Failed;
        attempt.Complete(ExtractionStatus, null, ExtractionError, null, completedAt);
        UpdatedAt = completedAt;
    }

    private void EnsureActiveAttempt(ExtractionAttempt attempt)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        if (ExtractionStatus != ExtractionStatus.Extracting || !_extractionAttempts.Contains(attempt) || attempt.Status != ExtractionStatus.Extracting)
            throw new InvalidOperationException("The extraction attempt is not active for this article.");
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed record ArticleExtractionData(
    string? Title,
    string? Author,
    string? Description,
    DateTimeOffset? PublishedAt,
    string MainContent,
    string? FeaturedImageUrl,
    string ExtractionMethod,
    IReadOnlyList<string> Warnings,
    string ContentFormat = "PlainText");
