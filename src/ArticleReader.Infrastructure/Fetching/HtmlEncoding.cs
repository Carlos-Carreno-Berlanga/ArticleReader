using System.Text;
using System.Text.RegularExpressions;

namespace ArticleReader.Infrastructure.Fetching;

internal static class HtmlEncoding
{
    private const int SniffLength = 4096;
    private static readonly Regex MetaCharsetPattern = new(
        @"<meta\b[^>]*\bcharset\s*=\s*(?:[""']\s*)?(?<charset>[a-zA-Z0-9._:-]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex XmlEncodingPattern = new(
        @"<\?xml\b[^>]*\bencoding\s*=\s*[""'](?<charset>[a-zA-Z0-9._:-]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    static HtmlEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static string Decode(byte[] bytes, string? declaredCharset, out string encodingName)
    {
        var (encoding, offset) = Detect(bytes, declaredCharset);
        encodingName = encoding.WebName;
        return encoding.GetString(bytes, offset, bytes.Length - offset);
    }

    private static (Encoding Encoding, int Offset) Detect(byte[] bytes, string? declaredCharset)
    {
        if (TryDetectBom(bytes, out var bomEncoding, out var bomLength))
            return (bomEncoding, bomLength);

        var charset = NormalizeCharset(declaredCharset) ?? SniffCharset(bytes);
        if (charset is not null && TryGetEncoding(charset, out var declaredEncoding))
            return (declaredEncoding, 0);

        return (Encoding.UTF8, 0);
    }

    private static bool TryDetectBom(byte[] bytes, out Encoding encoding, out int length)
    {
        if (bytes.Length >= 4 && bytes[0] == 0x00 && bytes[1] == 0x00 && bytes[2] == 0xFE && bytes[3] == 0xFF)
        {
            encoding = new UTF32Encoding(bigEndian: true, byteOrderMark: false);
            length = 4;
            return true;
        }
        if (bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xFE && bytes[2] == 0x00 && bytes[3] == 0x00)
        {
            encoding = new UTF32Encoding(bigEndian: false, byteOrderMark: false);
            length = 4;
            return true;
        }
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            encoding = Encoding.BigEndianUnicode;
            length = 2;
            return true;
        }
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            encoding = Encoding.Unicode;
            length = 2;
            return true;
        }
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            encoding = Encoding.UTF8;
            length = 3;
            return true;
        }

        encoding = Encoding.UTF8;
        length = 0;
        return false;
    }

    private static string? SniffCharset(byte[] bytes)
    {
        var length = Math.Min(bytes.Length, SniffLength);
        var head = Encoding.ASCII.GetString(bytes, 0, length);
        var match = MetaCharsetPattern.Match(head);
        if (match.Success) return NormalizeCharset(match.Groups["charset"].Value);
        match = XmlEncodingPattern.Match(head);
        return match.Success ? NormalizeCharset(match.Groups["charset"].Value) : null;
    }

    private static string? NormalizeCharset(string? charset)
    {
        if (string.IsNullOrWhiteSpace(charset)) return null;
        var value = charset.Trim().Trim('"', '\'').Split(';', 2)[0].Trim().ToLowerInvariant();
        return value switch
        {
            "utf8" => "utf-8",
            "latin1" or "latin-1" or "iso-8859-1" or "iso8859-1" or "iso_8859-1" or "l1" => "windows-1252",
            _ => value
        };
    }

    private static bool TryGetEncoding(string charset, out Encoding encoding)
    {
        try
        {
            encoding = Encoding.GetEncoding(charset);
            return true;
        }
        catch (ArgumentException)
        {
            encoding = Encoding.UTF8;
            return false;
        }
    }
}
