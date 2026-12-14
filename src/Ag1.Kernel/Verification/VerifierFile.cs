using System.Text.Json;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;

namespace Ag1.Kernel.Verification;

/// <summary>
/// <c>.ag1s/verify.json</c> (P4.4 contract 8; plan revision 42, design notes C7, R10): at
/// most 16 verifiers, each a profile as <c>verifiers.json</c> writes one, within the limits R10 states. The file is
/// written by whoever can write the workspace, so it is read as hostile: anything outside its shape makes it invalid,
/// and an invalid file is never passed over (R12).
/// </summary>
/// <param name="Digest">The SHA-256 of the file's bytes.</param>
/// <param name="Profiles">Its verifiers, in the file's order.</param>
internal sealed record VerifierFile(Sha256Digest Digest, IReadOnlyList<VerifierProfile> Profiles)
{
    /// <summary>The most verifiers the file may define.</summary>
    public const int MaxVerifiers = 16;

    /// <summary>The most arguments a command may have, and the longest one.</summary>
    public const int MaxArguments = 64, MaxArgumentLength = 1024;

    /// <summary>The longest verifier id.</summary>
    public const int MaxId = 64;

    /// <summary>The most protected globs, marker names and marker extensions.</summary>
    public const int MaxGlobs = 32, MaxMarkers = 16;

    private static readonly string[] EntryMembers = ["id", "markers", "build", "test", "noTests", "protectedGlobs"];
    private static readonly string[] MarkerMembers = ["names", "extensions", "cmakeDirectory"];
    private static readonly string[] CommandMembers = ["program", "arguments"];
    private static readonly string[] NoTestsMembers = ["rule", "text"];
    private static readonly string[] Rules = ["contains", "rust", "go"];

    /// <summary>
    /// The file the detection read (R9): null with no problem when there is none; null with a problem when it is
    /// invalid; otherwise the file.
    /// </summary>
    public static VerifierFile? Read(JsonElement detected, out string? problem)
    {
        problem = null;
        if (detected.ValueKind != JsonValueKind.Object || !detected.TryGetProperty("verifyFile", out JsonElement read) || read.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        try
        {
            if (read.TryGetProperty("problem", out JsonElement unread) && unread.ValueKind == JsonValueKind.String)
            {
                throw Invalid(unread.GetString()!);
            }

            if (!Sha256Digest.TryParse("sha256:" + read.GetProperty("sha256").GetString(), out Sha256Digest digest))
            {
                throw Invalid("its digest as detected is malformed");
            }

            using JsonDocument file = Parse(read.GetProperty("text").GetString()!);
            return new VerifierFile(digest, ReadProfiles(file.RootElement));
        }
        catch (FormatException invalid)
        {
            problem = ".ag1s/verify.json is invalid: " + invalid.Message;
            return null;
        }
    }

    private static JsonDocument Parse(string text)
    {
        try
        {
            return JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 16, AllowDuplicateProperties = false });
        }
        catch (JsonException malformed)
        {
            throw Invalid("it is not JSON (" + malformed.Message + ")");
        }
    }

    private static List<VerifierProfile> ReadProfiles(JsonElement root)
    {
        Members(root, ["verifiers"], "the file");
        JsonElement list = Required(root, "verifiers", JsonValueKind.Array, "the file");
        if (list.GetArrayLength() is 0 or > MaxVerifiers)
        {
            throw Invalid($"it defines {list.GetArrayLength()} verifiers; it may define 1 to {MaxVerifiers}");
        }

        var profiles = new List<VerifierProfile>();
        foreach (JsonElement entry in list.EnumerateArray())
        {
            VerifierProfile profile = Profile(entry, profiles.Count);
            if (profiles.Any(known => string.Equals(known.Id, profile.Id, StringComparison.Ordinal)))
            {
                throw Invalid($"the verifier {profile.Id} is defined twice");
            }

            profiles.Add(profile);
        }

        return profiles;
    }

    private static VerifierProfile Profile(JsonElement entry, int index)
    {
        string where = $"verifier {index + 1}";
        Members(entry, EntryMembers, where);
        string id = Text(Required(entry, "id", JsonValueKind.String, where), where + "'s id", MaxId);
        if (!id.All(static c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '-' or '_'))
        {
            throw Invalid($"{where}'s id {id} is not 1 to {MaxId} lower-case letters, digits, dots, hyphens or underscores");
        }

        where = "verifier " + id;
        string[] names = [], extensions = [];
        bool cmake = false;
        bool marked = entry.TryGetProperty("markers", out JsonElement markers);
        if (marked)
        {
            if (markers.ValueKind != JsonValueKind.Object)
            {
                throw Invalid($"{where}'s markers is not an object");
            }

            Members(markers, MarkerMembers, where + "'s markers");
            names = Strings(markers, "names", MaxMarkers, where + "'s marker names", static name => name.IndexOfAny(['/', '\\', ':']) < 0);
            extensions = Strings(markers, "extensions", MaxMarkers, where + "'s marker extensions", static extension => extension.Length > 1 && extension[0] == '.' && extension.IndexOfAny(['/', '\\', ':']) < 0);
            cmake = markers.TryGetProperty("cmakeDirectory", out JsonElement directory) && Boolean(directory, where + "'s cmakeDirectory");
        }

        VerifierCommand? build = entry.TryGetProperty("build", out JsonElement builds) ? Command(builds, where + "'s build") : null;
        VerifierCommand test = Command(Required(entry, "test", JsonValueKind.Object, where), where + "'s test");
        (string rule, string? text) = entry.TryGetProperty("noTests", out JsonElement noTests) ? NoTests(noTests, where) : ("none", null);
        string[] globs = Strings(entry, "protectedGlobs", MaxGlobs, where + "'s protected globs", static glob => PathGlob.TryParse(glob, out _, out _));
        return new VerifierProfile(id, names, extensions, cmake, build, test, rule, text, globs) { FromFile = true, MarkedAlways = !marked };
    }

    private static VerifierCommand Command(JsonElement command, string where)
    {
        if (command.ValueKind != JsonValueKind.Object)
        {
            throw Invalid($"{where} is not an object");
        }

        Members(command, CommandMembers, where);
        string program = Text(Required(command, "program", JsonValueKind.String, where), where + "'s program", 255);
        if (program.IndexOfAny(['/', '\\', ':']) >= 0 || program.StartsWith('.')
            || !(program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || program.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)))
        {
            throw Invalid($"{where}'s program {program} is not a bare file name ending in .exe or .cmd");
        }

        string[] arguments = Strings(command, "arguments", MaxArguments, where + "'s arguments", static argument => argument.Length <= MaxArgumentLength && !argument.Contains('\0', StringComparison.Ordinal), allowEmpty: true);
        return new VerifierCommand(program, arguments, []);
    }

    private static (string Rule, string? Text) NoTests(JsonElement noTests, string where)
    {
        if (noTests.ValueKind != JsonValueKind.Object)
        {
            throw Invalid($"{where}'s noTests is not an object");
        }

        Members(noTests, NoTestsMembers, where + "'s noTests");
        string rule = Text(Required(noTests, "rule", JsonValueKind.String, where + "'s noTests"), where + "'s noTests rule", 16);
        if (!Rules.Contains(rule, StringComparer.Ordinal))
        {
            throw Invalid($"{where}'s noTests rule {rule} is not contains, rust or go");
        }

        bool hasText = noTests.TryGetProperty("text", out JsonElement given);
        if (string.Equals(rule, "contains", StringComparison.Ordinal) != hasText)
        {
            throw Invalid($"{where}'s noTests has a text exactly when its rule is contains");
        }

        return (rule, hasText ? Text(given, where + "'s noTests text", 256) : null);
    }

    private static void Members(JsonElement holder, string[] allowed, string where)
    {
        if (holder.ValueKind != JsonValueKind.Object)
        {
            throw Invalid($"{where} is not an object");
        }

        foreach (JsonProperty member in holder.EnumerateObject())
        {
            if (!allowed.Contains(member.Name, StringComparer.Ordinal))
            {
                throw Invalid($"{where} has the unknown member {member.Name}");
            }
        }
    }

    private static JsonElement Required(JsonElement holder, string name, JsonValueKind kind, string where) =>
        holder.TryGetProperty(name, out JsonElement value) && value.ValueKind == kind
            ? value
            : throw Invalid($"{where} has no {name} of the right kind");

    private static string Text(JsonElement value, string what, int longest) =>
        value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text && text.Length <= longest
            ? text
            : throw Invalid($"{what} is not a string of 1 to {longest} characters");

    private static bool Boolean(JsonElement value, string what) =>
        value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : throw Invalid($"{what} is not true or false");

    private static string[] Strings(JsonElement holder, string name, int most, string what, Func<string, bool> valid, bool allowEmpty = false)
    {
        if (!holder.TryGetProperty(name, out JsonElement list))
        {
            return [];
        }

        if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > most)
        {
            throw Invalid($"{what} is not a list of at most {most}");
        }

        string[] items = [.. list.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.String ? item.GetString()! : throw Invalid($"{what} holds something that is not a string"))];
        string? bad = items.FirstOrDefault(item => (item.Length == 0 && !allowEmpty) || !valid(item));
        return bad is null ? items : throw Invalid($"{what} holds {bad}, which is outside their limits");
    }

    private static FormatException Invalid(string message) => new(message);
}
