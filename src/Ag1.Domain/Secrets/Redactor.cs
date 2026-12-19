using System.Text.RegularExpressions;

namespace Ag1.Domain.Secrets;

/// <summary>
/// Removes secrets from text that leaves the process (design spec P5.3, P5.4 contract 3; plan revision 61, C2): an error, a
/// log line, a journal payload. Substring replacement is not the only defence. It removes every value it was told of,
/// longest first, and also the shapes of known keys, whether or not anyone told it: <c>sk-ant-</c> and <c>sk-</c> keys,
/// bearer tokens and <c>x-api-key</c> header lines. Each becomes <c>[redacted]</c>. A value shorter than
/// <see cref="MinTold"/> is not taken, since replacing it would garble ordinary text; a vault refuses to store one. The
/// expressions run with a 100 ms limit, and a text they cannot finish within it is redacted whole.
/// </summary>
public sealed class Redactor
{
    /// <summary>What a removed secret becomes.</summary>
    public const string Mark = "[redacted]";

    /// <summary>The shortest value the redactor is told of.</summary>
    public const int MinTold = 8;

    private static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(100);

    // Known key shapes. The Anthropic shape comes before the general one so the whole key is taken.
    // A required literal lets long, ordinary logs skip regex work without increasing the timeout.
    // It must occur in every match of its expression, including mixed-case headers.
    private static readonly (string Literal, Regex Pattern)[] Shapes =
    [
        ("sk-ant-", new(@"sk-ant-[A-Za-z0-9_\-]{8,}", RegexOptions.CultureInvariant, Limit)),
        ("sk-", new(@"sk-[A-Za-z0-9_\-]{16,}", RegexOptions.CultureInvariant, Limit)),
        ("_", new(@"(?:gh[pousr]_|github_pat_)[A-Za-z0-9_]{16,}", RegexOptions.CultureInvariant, Limit)),
        ("bearer", new(@"(?i)\bbearer\s+[A-Za-z0-9._~+/=\-]{8,}", RegexOptions.CultureInvariant, Limit)),
        ("x-api-key", new(@"(?im)\bx-api-key\s*[:=]\s*\S+", RegexOptions.CultureInvariant, Limit)),
    ];

    private readonly Lock _gate = new();
    private string[] _told = [];

    /// <summary>The one redactor of the process, which every vault tells and every writer of text out asks.</summary>
    public static Redactor Shared { get; } = new();

    /// <summary>Takes <paramref name="value"/> as a secret to remove from now on; one shorter than <see cref="MinTold"/> is refused.</summary>
    /// <returns>Whether it was taken.</returns>
    public bool Tell(SecretValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length < MinTold)
        {
            return false;
        }

        string text = value.Use(static span => new string(span));
        lock (_gate)
        {
            if (!_told.Contains(text, StringComparer.Ordinal))
            {
                _told = [.. _told.Append(text).OrderByDescending(static told => told.Length).ThenBy(static told => told, StringComparer.Ordinal)];
            }
        }

        return true;
    }

    /// <summary><paramref name="text"/> without any secret it was told of and without any known key shape.</summary>
    public string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text ?? string.Empty;
        }

        string[] told;
        lock (_gate)
        {
            told = _told;
        }

        string result = text;
        foreach (string secret in told)
        {
            result = result.Replace(secret, Mark, StringComparison.Ordinal);
        }

        try
        {
            foreach ((string literal, Regex shape) in Shapes)
            {
                if (result.Contains(literal, StringComparison.OrdinalIgnoreCase))
                {
                    result = shape.Replace(result, Mark);
                }
            }
        }
        catch (RegexMatchTimeoutException)
        {
            // What cannot be proven free of a key is not let out.
            return Mark;
        }

        return result;
    }
}
