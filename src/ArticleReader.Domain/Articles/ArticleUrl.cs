namespace ArticleReader.Domain.Articles;

public sealed record ArticleUrl
{
    private ArticleUrl(string original, string normalized)
    {
        Original = original;
        Normalized = normalized;
    }

    public string Original { get; }
    public string Normalized { get; }
    public string SourceDomain => new Uri(Normalized).Host;

    public static ArticleUrl Parse(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri))
            throw new ArgumentException("A valid absolute article URL is required.", nameof(value));

        if (value.Trim().Length > 2048)
            throw new ArgumentException("Article URLs cannot exceed 2048 characters.", nameof(value));

        if (uri.Scheme is not ("http" or "https") || string.IsNullOrWhiteSpace(uri.Host) || uri.UserInfo.Length > 0)
            throw new ArgumentException("Only HTTP and HTTPS article URLs without embedded credentials are supported.", nameof(value));

        var builder = new UriBuilder(uri) { Fragment = string.Empty };
        if (builder.Path.Length > 1)
            builder.Path = builder.Path.TrimEnd('/');

        return new ArticleUrl(value.Trim(), builder.Uri.AbsoluteUri);
    }
}
