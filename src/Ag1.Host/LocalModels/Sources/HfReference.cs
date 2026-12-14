using System.Text.RegularExpressions;
using Ag1.Domain.Errors;

namespace Ag1.Host.LocalModels.Sources;

/// <summary>
/// What the owner pasted to name a model on Hugging Face, read the ways people copy it: a link to the repository or to a file
/// (<c>https://huggingface.co/Qwen/Qwen3-8B-GGUF/blob/main/Qwen3-8B-Q4_K_M.gguf</c>), <c>owner/repository</c>,
/// <c>owner/repository/file.gguf</c>, or <c>owner/repository:Q4_K_M</c> as llama.cpp's <c>-hf</c> takes it. Only the main branch is read.
/// </summary>
/// <param name="Repository">The repository, <c>owner/name</c>.</param>
/// <param name="File">The file's path in it; null when only the repository is named.</param>
/// <param name="Quantisation">The quantisation asked for with <c>:</c>; null when none.</param>
internal sealed partial record HfReference(string Repository, string? File, string? Quantisation)
{
    /// <summary>Reads <paramref name="reference"/>.</summary>
    /// <exception cref="Ag1Exception">It names no Hugging Face repository.</exception>
    public static HfReference Parse(string reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        string text = reference.Trim();
        foreach (string prefix in (string[])["https://", "http://"])
        {
            text = text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? text[prefix.Length..] : text;
        }

        foreach (string host in (string[])["www.huggingface.co/", "huggingface.co/", "hf.co/"])
        {
            text = text.StartsWith(host, StringComparison.OrdinalIgnoreCase) ? text[host.Length..] : text;
        }

        text = text.Split('?', '#')[0].Trim('/');
        string[] parts = text.Split('/');
        if (parts.Length < 2)
        {
            throw Refused(reference);
        }

        string? quantisation = null;
        string name = parts[1];
        if (parts.Length == 2 && name.IndexOf(':', StringComparison.Ordinal) is var colon and > 0)
        {
            (name, quantisation) = (name[..colon], name[(colon + 1)..]);
        }

        string[] path = parts.Length > 3 && parts[2] is "blob" or "resolve" or "tree"
            ? string.Equals(parts[3], "main", StringComparison.Ordinal) ? parts[4..] : throw new Ag1Exception(ErrorCodes.LocalDownloadRefused, "Only a repository's main branch is downloaded; link to a file on main.")
            : parts[2..];
        if (!Segment().IsMatch(parts[0]) || !Segment().IsMatch(name) || path.Any(static segment => segment is "" or "." or ".." || segment.Contains('\\', StringComparison.Ordinal)))
        {
            throw Refused(reference);
        }

        string? file = path.Length == 0 ? null : string.Join('/', path);
        if (file is not null && !file.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
        {
            throw new Ag1Exception(ErrorCodes.LocalDownloadRefused, $"{file} is not a .gguf file; a local model is a GGUF file.");
        }

        return new HfReference(parts[0] + "/" + name, file, quantisation is { Length: > 0 } ? quantisation : null);
    }

    private static Ag1Exception Refused(string reference) => new(ErrorCodes.LocalDownloadRefused, $"'{reference}' does not name a Hugging Face repository. Paste a link to it, or write it as owner/name, such as Qwen/Qwen3-8B-GGUF.");

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,95}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex Segment();
}
