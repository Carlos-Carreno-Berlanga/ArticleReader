namespace ArticleReader.Domain.Articles;

public sealed class ExtractionAttempt
{
    private ExtractionAttempt() { }

    internal ExtractionAttempt(Guid articleId, DateTimeOffset startedAt)
    {
        Id = Guid.NewGuid();
        ArticleId = articleId;
        StartedAt = startedAt;
        Status = ExtractionStatus.Extracting;
    }

    public Guid Id { get; private set; }
    public Guid ArticleId { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public ExtractionStatus Status { get; private set; }
    public string? ExtractionMethod { get; private set; }
    public string? Error { get; private set; }
    public string? Warnings { get; private set; }

    internal void Complete(ExtractionStatus status, string? method, string? error, string? warnings, DateTimeOffset completedAt)
    {
        if (Status != ExtractionStatus.Extracting)
            throw new InvalidOperationException("Only an active extraction attempt can be completed.");

        if (status is ExtractionStatus.Pending or ExtractionStatus.Extracting)
            throw new ArgumentOutOfRangeException(nameof(status), "A completed attempt must have a terminal status.");

        Status = status;
        ExtractionMethod = method;
        Error = error;
        Warnings = warnings;
        CompletedAt = completedAt;
    }
}
