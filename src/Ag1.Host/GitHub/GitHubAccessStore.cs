using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.GitHub;

namespace Ag1.Host.GitHub;

/// <summary>
/// The owner's GitHub access table (2026-12-03), kept in <c>github-access.json</c> of the data directory and read at every GitHub request
/// of every session, so that a change applies to the next one. Version 2 holds the default level, the default setting of each kind of
/// write, the two caps (models on this PC, cloud models) and the rules, each with its own settings where it has them. Every change is
/// appended, whole and with its time, to <c>github-access-history.jsonl</c> beside it. A version 1 file is moved to version 2 the first
/// time it is read, without losing a rule: its copy is kept as <c>github-access.v1.json</c>. With no file the table is the one the product
/// starts with; a file that cannot be read fails closed: no model may use GitHub until the owner sets the table again, and the table says so.
/// </summary>
internal sealed class GitHubAccessStore
{
    /// <summary>The version of the file this writes.</summary>
    public const int Version = 2;

    /// <summary>How the table is read, in plain words.</summary>
    public const string Explanation =
        "The default applies to every repository and every model. A rule can name one repository (owner/name), all of one owner's (owner/*), "
        + "one model, models on this PC or cloud models. The rule that names a request most exactly decides it; when two are equally exact, the "
        + "stricter one wins. The caps for models on this PC and cloud models are never exceeded, whatever a rule says. Under read and write, "
        + "each kind of write is allowed, asks you first, or is off.";

    private const string Unreadable = "The GitHub access table could not be read, so no model may use GitHub until you set it again in Settings, GitHub.";

    private readonly string _file;
    private readonly string _history;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private GitHubAccessPolicy _policy;

    /// <summary>The table of the data directory <paramref name="dataDirectory"/>, read now; a version 1 file is moved to version 2.</summary>
    public GitHubAccessStore(string dataDirectory, TimeProvider time)
    {
        _file = Path.Combine(dataDirectory, "github-access.json");
        _history = Path.Combine(dataDirectory, "github-access-history.jsonl");
        _time = time;
        if (!File.Exists(_file))
        {
            _policy = Normal(GitHubAccessPolicy.Initial);
            return;
        }

        (GitHubAccessPolicy? read, int version) = Read(_file);
        if (read is null)
        {
            _policy = GitHubAccessPolicy.Closed;
            Problem = Unreadable;
            return;
        }

        _policy = read;
        if (version < Version)
        {
            Migrate(read);
        }
    }

    /// <summary>What is wrong with the table, in plain words; null for nothing.</summary>
    public string? Problem { get; private set; }

    /// <summary>The table now.</summary>
    public GitHubAccessPolicy Policy
    {
        get
        {
            lock (_gate)
            {
                return _policy;
            }
        }
    }

    /// <summary>Told whenever the table changed; the Host sends <c>github.changed</c>.</summary>
    public Action? Changed { get; set; }

    /// <summary>The table as the methods answer it.</summary>
    public GitHubAccessBody Body()
    {
        lock (_gate)
        {
            return GitHubAccessBodies.BodyOf(_policy, Problem is null ? Explanation : Problem + " " + Explanation) with { Revision = RevisionOf(_policy) };
        }
    }

    private static string RevisionOf(GitHubAccessPolicy policy) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encode(policy, indented: false)));

    /// <summary>Replaces the table with <paramref name="body"/>, once it is checked, and records the change.</summary>
    /// <exception cref="Ag1Exception">With <c>AG1-GH-007</c>: the table cannot be kept; nothing changed.</exception>
    public GitHubAccessBody Set(GitHubAccessBody body, bool requireRevision = false)
    {
        ArgumentNullException.ThrowIfNull(body);
        GitHubAccessBody result;
        lock (_gate)
        {
            if ((requireRevision || body.Revision is not null) && !string.Equals(body.Revision, RevisionOf(_policy), StringComparison.Ordinal))
            {
                throw new Ag1Exception(ErrorCodes.GitHubAccessInvalid, "GitHub permissions changed or your app needs an update. Reload the rules and try again. Nothing was changed.");
            }

            GitHubAccessPolicy policy = GitHubAccessBodies.PolicyOf(body);
            policy = body.Caps is null ? policy with { Caps = _policy.Caps } : policy;
            policy = body.DefaultClasses is null ? policy with { DefaultClasses = _policy.DefaultClasses } : policy;
            policy = body.Switches is null ? policy with { Switches = _policy.Switches } : policy;
            policy = Normal(policy);
            if (policy.Refusal() is { } refusal)
            {
                throw new Ag1Exception(ErrorCodes.GitHubAccessInvalid, refusal + " Nothing was changed.");
            }

            Write(policy);
            _policy = policy;
            Problem = null;
            result = Body();
        }

        Changed?.Invoke();
        return result;
    }

    /// <summary>The access word of <paramref name="access"/>.</summary>
    public static string Word(GitHubAccess access) => GitHubAccessBodies.Word(access);

    /// <summary>
    /// A version 1 table as version 2 (2026-12-03): a rule for every repository and local or cloud models becomes that cap, so that no
    /// more exact rule can raise it any more; when it gave more than the default, the rule is kept too, so that the raise is not lost.
    /// Every other rule is kept as it was, with the default settings of each kind of write.
    /// </summary>
    public static GitHubAccessPolicy Migrated(GitHubAccessPolicy version1)
    {
        ArgumentNullException.ThrowIfNull(version1);
        GitHubAccess local = GitHubAccess.Write;
        GitHubAccess cloud = GitHubAccess.Write;
        var rules = new List<GitHubAccessRule>();
        foreach (GitHubAccessRule rule in version1.Rules)
        {
            bool everywhere = string.Equals(rule.Repository, GitHubAccessRule.Any, StringComparison.Ordinal);
            bool isLocal = everywhere && string.Equals(rule.Model, GitHubAccessRule.LocalModels, StringComparison.OrdinalIgnoreCase);
            bool isCloud = everywhere && string.Equals(rule.Model, GitHubAccessRule.CloudModels, StringComparison.OrdinalIgnoreCase);
            if (isLocal)
            {
                local = Min(local, rule.Access);
            }
            else if (isCloud)
            {
                cloud = Min(cloud, rule.Access);
            }

            if (!(isLocal || isCloud) || rule.Access > version1.Default)
            {
                rules.Add(rule);
            }
        }

        return Normal(version1 with { Rules = rules, Caps = new GitHubModelCaps(local, cloud) });
    }

    private static GitHubAccess Min(GitHubAccess a, GitHubAccess b) => a < b ? a : b;

    private static GitHubAccessPolicy Normal(GitHubAccessPolicy policy) =>
        policy with { DefaultClasses = policy.DefaultClasses ?? GitHubClasses.Defaults, Caps = policy.Caps ?? GitHubModelCaps.None };

    private void Migrate(GitHubAccessPolicy version1)
    {
        GitHubAccessPolicy migrated = Migrated(version1);
        try
        {
            string backup = Path.Combine(Path.GetDirectoryName(_file)!, "github-access.v1.json");
            if (!File.Exists(backup))
            {
                File.Copy(_file, backup);
            }

            Write(migrated);
            _policy = migrated;
        }
        catch (Exception unwritten) when (unwritten is IOException or UnauthorizedAccessException)
        {
            // The file stays as it was; the table is the migrated one in memory, and is written at the owner's next change.
            _policy = migrated;
        }
    }

    private void Write(GitHubAccessPolicy policy)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        string partial = _file + ".partial";
        File.WriteAllBytes(partial, Encode(policy, indented: true));
        File.Move(partial, _file, overwrite: true);
        File.AppendAllText(_history, Entry(policy));
    }

    private string Entry(GitHubAccessPolicy policy)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("at", _time.GetUtcNow().ToString("O", CultureInfo.InvariantCulture));
            writer.WritePropertyName("table");
            using JsonDocument table = JsonDocument.Parse(Encode(policy, indented: false));
            table.RootElement.WriteTo(writer);
            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(buffer.ToArray()) + "\n";
    }

    /// <summary>The file of a table: <c>version</c>, <c>default</c>, <c>defaultClasses</c>, <c>caps</c>, <c>switches</c>, <c>rules</c>.</summary>
    internal static byte[] Encode(GitHubAccessPolicy policy, bool indented)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = indented }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", Version);
            writer.WriteString("default", Word(policy.Default));
            Classes(writer, "defaultClasses", policy.DefaultClasses ?? GitHubClasses.Defaults);
            GitHubModelCaps caps = policy.CapsOrNone;
            writer.WriteStartObject("caps");
            writer.WriteString("local", Word(caps.Local));
            writer.WriteString("cloud", Word(caps.Cloud));
            writer.WriteEndObject();
            GitHubSwitches switches = policy.SwitchesOrDefault;
            writer.WriteStartObject("switches");
            writer.WriteBoolean("askAfterOutside", switches.AskAfterOutside);
            writer.WriteBoolean("coAuthor", switches.CoAuthor);
            writer.WriteBoolean("fullRightsSignIn", switches.FullRightsSignIn);
            writer.WriteEndObject();
            writer.WriteStartArray("rules");
            foreach (GitHubAccessRule rule in policy.Rules)
            {
                writer.WriteStartObject();
                writer.WriteString("repository", rule.Repository);
                writer.WriteString("model", rule.Model);
                writer.WriteString("access", Word(rule.Access));
                if (rule.Classes is { } classes)
                {
                    Classes(writer, "classes", classes);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return buffer.ToArray();
    }

    private static void Classes(Utf8JsonWriter writer, string name, GitHubClasses classes)
    {
        writer.WriteStartObject(name);
        foreach (GitHubActionClass actionClass in GitHubClasses.Writes)
        {
            writer.WriteString(GitHubClasses.Key(actionClass), GitHubClasses.Word(classes.Of(actionClass)));
        }

        writer.WriteEndObject();
    }

    /// <summary>The table of a file and its version; null when it cannot be read, is of a later version, or is not a table that can be kept.</summary>
    private static (GitHubAccessPolicy? Policy, int Version) Read(string file)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(file));
            JsonElement root = document.RootElement;
            int version = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("version", out JsonElement given) ? given.GetInt32() : 1;
            if (version is < 1 or > Version)
            {
                return (null, version);
            }

            var rules = new List<GitHubAccessRuleBody>();
            if (root.TryGetProperty("rules", out JsonElement listed) && listed.ValueKind == JsonValueKind.Array)
            {
                rules.AddRange(listed.EnumerateArray().Select(static rule => new GitHubAccessRuleBody(Text(rule, "repository"), Text(rule, "model"), Text(rule, "access"), Words(rule, "classes"))));
            }

            GitHubCapsBody? caps = root.TryGetProperty("caps", out JsonElement capped) && capped.ValueKind == JsonValueKind.Object ? new GitHubCapsBody(Text(capped, "local"), Text(capped, "cloud")) : null;
            GitHubAccessPolicy policy = GitHubAccessBodies.PolicyOf(new GitHubAccessBody(Text(root, "default"), rules, null, Words(root, "defaultClasses"), caps, Switches(root)));
            policy = version == 1 ? policy : Normal(policy);
            return (policy.Refusal() is null ? policy : null, version);
        }
        catch (Exception unreadable) when (unreadable is JsonException or IOException or UnauthorizedAccessException or Ag1Exception or InvalidOperationException or FormatException)
        {
            return (null, 0);
        }
    }

    /// <summary>The switches of a file; null when it has none, so that each is its default. A switch that is not true or false is its default too.</summary>
    private static GitHubSwitchesBody? Switches(JsonElement root)
    {
        if (!root.TryGetProperty("switches", out JsonElement switches) || switches.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        GitHubSwitches defaults = GitHubSwitches.Defaults;
        bool Flag(string name, bool fallback) => switches.TryGetProperty(name, out JsonElement value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : fallback;
        return new GitHubSwitchesBody(Flag("askAfterOutside", defaults.AskAfterOutside), Flag("coAuthor", defaults.CoAuthor), Flag("fullRightsSignIn", defaults.FullRightsSignIn));
    }

    private static Dictionary<string, string>? Words(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return value.EnumerateObject().ToDictionary(static member => member.Name, static member => member.Value.ValueKind == JsonValueKind.String ? member.Value.GetString()! : string.Empty, StringComparer.Ordinal);
    }

    private static string Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;
}
