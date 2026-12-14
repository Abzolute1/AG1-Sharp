using System.Text;
using System.Text.Json;
using Ag1.Contracts.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Model;

// Transcript format v1 (design spec P3.4 contract 9): a recorded model, one JSON object per line. Line 1 is
// { "format": "ag1s-transcript", "version": 1, "seed": <int> }; every further line answers one model request:
// { "expectRequestDigest": "<sha256>" | null, "respond": [ <stream events> ] }.

/// <summary>The first line of a transcript.</summary>
/// <param name="Format">Always <c>ag1s-transcript</c>.</param>
/// <param name="Version">Always 1.</param>
/// <param name="Seed">The seed of the run's random source.</param>
public sealed record TranscriptHeader(string Format, int Version, int Seed);

/// <summary>The answer to one model request.</summary>
/// <param name="ExpectRequestDigest">The digest the request must have in strict mode; null when it is not checked.</param>
/// <param name="Respond">The events of the response, in order.</param>
public sealed record TranscriptEntry(Sha256Digest? ExpectRequestDigest, IReadOnlyList<ModelEvent> Respond);

/// <summary>A parsed transcript.</summary>
public sealed class Transcript
{
    /// <summary>The value of the header's <c>format</c> member.</summary>
    public const string FormatName = "ag1s-transcript";

    /// <summary>The only version of the format.</summary>
    public const int FormatVersion = 1;

    /// <summary>Creates a transcript from its parts.</summary>
    public Transcript(int seed, IReadOnlyList<TranscriptEntry> entries)
    {
        Seed = seed;
        Entries = entries;
    }

    /// <summary>The seed of the run's random source.</summary>
    public int Seed { get; }

    /// <summary>The answers, one per model request, in order.</summary>
    public IReadOnlyList<TranscriptEntry> Entries { get; }

    /// <summary>Parses the lines of a transcript file. Blank lines are allowed only at the end.</summary>
    /// <exception cref="ProviderException">The text is not a transcript of format version 1.</exception>
    public static Transcript Parse(string text)
    {
        string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n').Split('\n');
        TranscriptHeader header = ParseLine(lines[0], 1, ModelJsonContext.Default.TranscriptHeader);
        if (!string.Equals(header.Format, FormatName, StringComparison.Ordinal) || header.Version != FormatVersion)
        {
            throw Malformed(1, $"the header must name format '{FormatName}' version {FormatVersion}");
        }

        var entries = new List<TranscriptEntry>(lines.Length - 1);
        for (int index = 1; index < lines.Length; index++)
        {
            TranscriptEntry entry = ParseLine(lines[index], index + 1, ModelJsonContext.Default.TranscriptEntry);
            if (entry.Respond.Contains(null!))
            {
                throw Malformed(index + 1, "an event is null");
            }

            entries.Add(entry);
        }

        return new Transcript(header.Seed, entries);
    }

    /// <summary>Writes the transcript back as the lines of a file, ending with a line feed.</summary>
    public string Format()
    {
        var text = new StringBuilder();
        text.Append(HeaderLine(Seed)).Append('\n');
        foreach (TranscriptEntry entry in Entries)
        {
            text.Append(EntryLine(entry)).Append('\n');
        }

        return text.ToString();
    }

    /// <summary>The header line of a transcript whose random source has <paramref name="seed"/>, without its line feed.</summary>
    internal static string HeaderLine(int seed) =>
        JsonSerializer.Serialize(new TranscriptHeader(FormatName, FormatVersion, seed), ModelJsonContext.Default.TranscriptHeader);

    /// <summary>The line of one answer, without its line feed.</summary>
    internal static string EntryLine(TranscriptEntry entry) => JsonSerializer.Serialize(entry, ModelJsonContext.Default.TranscriptEntry);

    private static T ParseLine<T>(string line, int number, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize(line, typeInfo) ?? throw Malformed(number, "the line is null");
        }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        {
            // An event without its kind is reported by the serializer as unsupported, not as malformed JSON.
            throw new ProviderException(ErrorCodes.TranscriptMalformed, $"Transcript line {number} is not well-formed.", error);
        }
    }

    private static ProviderException Malformed(int line, string problem) =>
        new(ErrorCodes.TranscriptMalformed, $"Transcript line {line} is not well-formed: {problem}.");
}
