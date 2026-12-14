using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Ag1.Kernel.Skills;

/// <summary>
/// A skill's <c>SKILL.md</c>, read (skills of 2026-12-10): its name, what it is for, whether the model and the owner may invoke it, its
/// argument hint and names, what is shown to the owner only, its body, and every note on what AG1 took leniently or ignores. Read
/// leniently as the format's guide for clients asks, except where AG1 cannot use the skill: no front matter, no description, or a name
/// outside the format's rules. A pure function of the bytes and the folder's name.
/// </summary>
public sealed partial record SkillDocument
{
    /// <summary>The most bytes a <c>SKILL.md</c> may have: 64 KiB, four times the 16 KiB a model is given at once.</summary>
    public const int MaxBytes = 64 * 1024;

    /// <summary>The most characters of a description the format allows.</summary>
    public const int MaxDescription = 1_024;

    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private SkillDocument(string name, string description, string body)
    {
        Name = name;
        Description = description;
        Body = body;
    }

    /// <summary>The skill's name, as the owner types it and the model reads it.</summary>
    public string Name { get; }

    /// <summary>What the skill does and when to use it, as one line.</summary>
    public string Description { get; }

    /// <summary>Claude Code's <c>when_to_use</c>, as one line; null when it has none.</summary>
    public string? WhenToUse { get; private init; }

    /// <summary>Whether the model is shown the skill and may read it (<c>disable-model-invocation</c> is not true).</summary>
    public bool ModelInvocable { get; private init; } = true;

    /// <summary>Whether the owner may invoke it with <c>/name</c> (<c>user-invocable</c> is not false).</summary>
    public bool UserInvocable { get; private init; } = true;

    /// <summary>What the owner is shown as the skill's arguments, such as <c>[from-tag] [to-tag]</c>; null when it gives none.</summary>
    public string? ArgumentHint { get; private init; }

    /// <summary>The names of its positional arguments, for <c>$name</c>; empty when it names none.</summary>
    public IReadOnlyList<string> Arguments { get; private init; } = [];

    /// <summary>Its licence, for the owner.</summary>
    public string? License { get; private init; }

    /// <summary>Its environment requirements, for the owner.</summary>
    public string? Compatibility { get; private init; }

    /// <summary>Its metadata, for the owner.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Metadata { get; private init; } = [];

    /// <summary>The instructions: the Markdown after the front matter.</summary>
    public string Body { get; }

    /// <summary>How many commands its text asks to be run before it is read (<c>!`cmd`</c> or a <c>```!</c> block); AG1 runs none.</summary>
    public int Commands { get; private init; }

    /// <summary>What AG1 took leniently or ignores, in the owner's words.</summary>
    public IReadOnlyList<string> Notes { get; private init; } = [];

    /// <summary>What the list a model is shown says of the skill: its description, then its <c>when_to_use</c>.</summary>
    public string Listing => WhenToUse is { } more ? Description + " " + more : Description;

    /// <summary>
    /// The skill in <paramref name="bytes"/>, the <c>SKILL.md</c> of the folder <paramref name="folder"/>; null, with the reason in plain
    /// words, when AG1 cannot use it.
    /// </summary>
    public static SkillDocument? Parse(string folder, ReadOnlySpan<byte> bytes, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (bytes.Length > MaxBytes)
        {
            problem = string.Create(CultureInfo.InvariantCulture, $"its SKILL.md has {bytes.Length:N0} bytes, more than the {MaxBytes:N0} AG1 reads");
            return null;
        }

        string text;
        try
        {
            text = Strict.GetString(bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? bytes[3..] : bytes);
        }
        catch (DecoderFallbackException)
        {
            problem = "its SKILL.md is not UTF-8 text";
            return null;
        }

        return FrontMatterReader.Read(text, out problem) is { } read ? From(folder, read, out problem) : null;
    }

    private static SkillDocument? From(string folder, FrontMatterRead read, out string? problem)
    {
        var notes = new List<string>(read.Notes);
        IReadOnlyDictionary<string, FrontMatterValue> fields = read.Fields;
        string? name = Text(fields, "name");
        if (name is null)
        {
            name = folder;
            notes.Add("it has no name, so its folder's name is used");
        }

        if (SkillName.Problem(name) is { } wrong)
        {
            problem = wrong;
            return null;
        }

        if (!string.Equals(name, folder, StringComparison.Ordinal))
        {
            notes.Add($"its name {name} is not its folder's name {folder}; it is known as {name}");
        }

        if (OneLine(Text(fields, "description")) is not { Length: > 0 } description)
        {
            problem = "it has no description, so no model could know when to use it";
            return null;
        }

        if (description.Length > MaxDescription)
        {
            notes.Add(string.Create(CultureInfo.InvariantCulture, $"its description has {description.Length:N0} characters, more than the {MaxDescription:N0} the format allows; it is used as it is"));
        }

        foreach (string field in fields.Keys)
        {
            if (SkillFields.Ignored.TryGetValue(field, out string? why))
            {
                notes.Add(why);
            }
            else if (!SkillFields.Honoured.Contains(field, StringComparer.Ordinal) && !SkillFields.Shown.Contains(field, StringComparer.Ordinal))
            {
                notes.Add(SkillFields.Unknown(field));
            }
        }

        int commands = InlineCommand().Count(read.Body) + read.Body.Split('\n').Count(static line => line.TrimStart().StartsWith("```!", StringComparison.Ordinal));
        if (commands > 0)
        {
            notes.Add(string.Create(CultureInfo.InvariantCulture, $"it asks for {commands} command(s) to be run before it is read (!`...`); AG1 runs none of them and leaves them as text"));
        }

        problem = null;
        return new SkillDocument(name, description, read.Body)
        {
            WhenToUse = OneLine(Text(fields, "when_to_use")) is { Length: > 0 } more ? more : null,
            ModelInvocable = !Flag(fields, "disable-model-invocation", false, notes),
            UserInvocable = Flag(fields, "user-invocable", true, notes),
            ArgumentHint = OneLine(Text(fields, "argument-hint")),
            Arguments = fields.GetValueOrDefault("arguments") is { } named ? named.List ?? [.. (named.Text ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries)] : [],
            License = OneLine(Text(fields, "license")),
            Compatibility = OneLine(Text(fields, "compatibility")),
            Metadata = fields.GetValueOrDefault("metadata")?.Map ?? [],
            Commands = commands,
            Notes = notes,
        };
    }

    private static string? Text(IReadOnlyDictionary<string, FrontMatterValue> fields, string name) => fields.GetValueOrDefault(name)?.AsText;

    /// <summary>Text as one line: every run of white space, line breaks among them, is one space.</summary>
    private static string? OneLine(string? text) => text is null ? null : string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static bool Flag(IReadOnlyDictionary<string, FrontMatterValue> fields, string name, bool absent, List<string> notes)
    {
        string? text = Text(fields, name)?.Trim();
        switch (text?.ToUpperInvariant())
        {
            case null:
                return absent;
            case "TRUE" or "YES":
                return true;
            case "FALSE" or "NO":
                return false;
            default:
                notes.Add($"{name} is '{text}', not true or false, so it is taken as {(absent ? "true" : "false")}");
                return absent;
        }
    }

    [GeneratedRegex(@"(?<=^|\s)!`[^`\n]+`", RegexOptions.Multiline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex InlineCommand();
}
