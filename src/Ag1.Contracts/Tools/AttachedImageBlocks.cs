using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Ag1.Contracts.Model;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Tools;

/// <summary>
/// Images attached to a prompt (images of 2026-12-04, D-P8-75), as the Host places them in the prompt a turn journals: after
/// everything else, one line per image, <c>&lt;attached-image name="…" type="image/png" sha256="sha256:…" width="W" height="H"
/// original="sha256:…"/&gt;</c>. The line names the blob of what the model is sent and the blob of the file as the user gave it; the
/// pixels are never in the prompt. Only the trailing run of such lines counts, each matched whole, so words the user typed cannot
/// become an image. The Kernel turns them into the message's <see cref="ImagePart"/>s; a client shows them as thumbnails.
/// </summary>
public static partial class AttachedImageBlocks
{
    /// <summary>What a line starts with.</summary>
    public const string Opening = "<attached-image ";

    /// <summary>The longest name a line keeps.</summary>
    public const int MaxName = 120;

    /// <summary>The line of <paramref name="image"/>, whose original file's bytes hash to <paramref name="original"/>.</summary>
    public static string Line(ImagePart image, Sha256Digest original)
    {
        ArgumentNullException.ThrowIfNull(image);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{Opening}name=\"{Safe(image.Name)}\" type=\"{image.MediaType}\" sha256=\"{image.Digest}\" width=\"{image.Width}\" height=\"{image.Height}\" original=\"{original}\"/>");
    }

    /// <summary>
    /// <paramref name="prompt"/> without its trailing image lines, and the images they name in order; the prompt as it is and none when
    /// it ends with no such line.
    /// </summary>
    public static (string Text, IReadOnlyList<AttachedImage> Images) Split(string prompt)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        if (!prompt.Contains(Opening, StringComparison.Ordinal))
        {
            return (prompt, []);
        }

        var images = new List<AttachedImage>();
        int end = prompt.Length;
        while (end > 0)
        {
            int start = prompt.LastIndexOf('\n', end - 1) + 1;
            Match line = Pattern().Match(prompt, start, end - start);
            if (!line.Success || images.Count >= ImageLimits.MaxPerMessage * 4 || Parsed(line) is not { } image)
            {
                break;
            }

            images.Add(image);
            end = start == 0 ? 0 : start - 1;
        }

        if (images.Count == 0)
        {
            return (prompt, []);
        }

        images.Reverse();
        return (prompt[..end].TrimEnd('\n'), images);
    }

    /// <summary>A name as a line keeps it: no quote, no angle bracket, no control character, at most <see cref="MaxName"/> characters.</summary>
    public static string Safe(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var text = new StringBuilder(Math.Min(name.Length, MaxName));
        foreach (char one in name)
        {
            if (text.Length == MaxName)
            {
                break;
            }

            text.Append(one is '"' or '<' or '>' or '&' || char.IsControl(one) ? '_' : one);
        }

        return text.Length == 0 ? "image" : text.ToString();
    }

    private static AttachedImage? Parsed(Match line)
    {
        if (!Sha256Digest.TryParse(line.Groups["sha"].Value, out Sha256Digest digest)
            || !Sha256Digest.TryParse(line.Groups["original"].Value, out Sha256Digest original)
            || !int.TryParse(line.Groups["w"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int width)
            || !int.TryParse(line.Groups["h"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int height)
            || width is < 1 or > ImageLimits.MaxSide || height is < 1 or > ImageLimits.MaxSide)
        {
            return null;
        }

        return new AttachedImage(new ImagePart(line.Groups["name"].Value, line.Groups["type"].Value, digest, width, height), original);
    }

    [GeneratedRegex(
        """\A<attached-image name="(?<name>[^"<>&\r\n]{1,120})" type="(?<type>image/png|image/jpeg)" sha256="(?<sha>sha256:[0-9a-f]{64})" width="(?<w>[0-9]{1,5})" height="(?<h>[0-9]{1,5})" original="(?<original>sha256:[0-9a-f]{64})"/>\z""",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex Pattern();
}
