namespace ArticleReader.Domain.Articles;

public enum ExtractionStatus
{
    Pending,
    Extracting,
    Succeeded,
    Failed,
    Unavailable
}
