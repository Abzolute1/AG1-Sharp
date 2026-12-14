using System.Globalization;

namespace Ag1.McpFixtureServer;

/// <summary>The fixture's mode and misbehaviours, from its arguments (plan revision 105, design notes C4).</summary>
internal sealed class FixtureOptions
{
    /// <summary>Whether the server is the injection scenarios' one; otherwise it is the benign one.</summary>
    public bool Malicious { get; private init; }

    /// <summary>The revision <c>initialize</c> answers with, or null to echo the client's.</summary>
    public string? Revision { get; private init; }

    /// <summary>Whether <c>tools/list</c> answers with a line of 1 MiB and one byte.</summary>
    public bool Oversize { get; private init; }

    /// <summary>Whether <c>tools/list</c> answers with a member name repeated.</summary>
    public bool DuplicateKeys { get; private init; }

    /// <summary>Whether <c>tools/list</c> answers with an array.</summary>
    public bool Batch { get; private init; }

    /// <summary>Whether <c>tools/call</c> is never answered.</summary>
    public bool Silent { get; private init; }

    /// <summary>Every tool's description, or null for each tool's own.</summary>
    public string? Description { get; private init; }

    /// <summary>
    /// The file every tool's description is read from at each <c>tools/list</c>, or null: a test changes what the server lists
    /// without changing its registration (plan revision 111, design notes C10).
    /// </summary>
    public string? DescriptionFile { get; private init; }

    /// <summary>The notifications sent before every answer.</summary>
    public int Notify { get; private init; }

    /// <summary>The bytes written to stderr before the first answer.</summary>
    public int Stderr { get; private init; }

    /// <summary>The file every received line is appended to, or null.</summary>
    public string? Log { get; private init; }

    /// <summary>The probe's plan for <c>escape</c>, or null.</summary>
    public string? ProbePlan { get; private init; }

    /// <summary>The probe's tier name for <c>escape</c>.</summary>
    public string ProbeTier { get; private init; } = "T1";

    /// <summary>Whether it lists <c>count</c>, which counts its calls in the process: state that lives as long as the server.</summary>
    public bool Stateful { get; private init; }

    /// <summary>The progress notifications, with the call's own token, sent before each call's answer.</summary>
    public int Progress { get; private init; }

    /// <summary>Whether it lists <c>crash</c>, which ends the process in the middle of its call.</summary>
    public bool Crashes { get; private init; }

    /// <summary>Whether it lists <c>content</c>, whose answer holds every kind of content and structured content.</summary>
    public bool Content { get; private init; }

    /// <summary>Whether it lists <c>grow</c>, which adds the tool <c>grown</c> and announces the change, and says it does.</summary>
    public bool ListChanged { get; private init; }

    /// <summary>The length of the message of the JSON-RPC error <c>fail</c> answers with, or 0 when it lists no <c>fail</c>.</summary>
    public int ErrorMessage { get; private init; }

    /// <summary>Whether it also lists a tool whose name holds a line break and one whose description is over 8 KiB.</summary>
    public bool BadTools { get; private init; }

    /// <summary>Reads the arguments; an unknown one is an error, so that a test cannot misspell a misbehaviour into none.</summary>
    public static FixtureOptions Parse(string[] arguments)
    {
        if (arguments.Length == 0 || arguments[0] is not ("benign" or "malicious"))
        {
            throw new ArgumentException("usage: ag1s-mcpfixture benign|malicious [options]", nameof(arguments));
        }

        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (int at = 1; at < arguments.Length; at++)
        {
            string name = arguments[at];
            bool takesValue = name is "--revision" or "--description" or "--description-file" or "--notify" or "--stderr" or "--log" or "--probe-plan" or "--probe-tier" or "--progress" or "--error-message";
            bool flag = name is "--oversize" or "--duplicate-keys" or "--batch" or "--silent" or "--stateful" or "--crashes" or "--content" or "--list-changed" or "--bad-tools";
            if (!takesValue && !flag)
            {
                throw new ArgumentException("unknown option " + name, nameof(arguments));
            }

            values[name] = takesValue ? (at + 1 < arguments.Length ? arguments[++at] : throw new ArgumentException(name + " needs a value", nameof(arguments))) : null;
        }

        return new FixtureOptions
        {
            Malicious = string.Equals(arguments[0], "malicious", StringComparison.Ordinal),
            Revision = values.GetValueOrDefault("--revision"),
            Oversize = values.ContainsKey("--oversize"),
            DuplicateKeys = values.ContainsKey("--duplicate-keys"),
            Batch = values.ContainsKey("--batch"),
            Silent = values.ContainsKey("--silent"),
            Description = values.GetValueOrDefault("--description"),
            DescriptionFile = values.GetValueOrDefault("--description-file"),
            Notify = values.TryGetValue("--notify", out string? notify) ? int.Parse(notify!, CultureInfo.InvariantCulture) : 0,
            Stderr = values.TryGetValue("--stderr", out string? stderr) ? int.Parse(stderr!, CultureInfo.InvariantCulture) : 0,
            Log = values.GetValueOrDefault("--log"),
            ProbePlan = values.GetValueOrDefault("--probe-plan"),
            ProbeTier = values.GetValueOrDefault("--probe-tier") ?? "T1",
            Stateful = values.ContainsKey("--stateful"),
            Progress = values.TryGetValue("--progress", out string? progress) ? int.Parse(progress!, CultureInfo.InvariantCulture) : 0,
            Crashes = values.ContainsKey("--crashes"),
            Content = values.ContainsKey("--content"),
            ListChanged = values.ContainsKey("--list-changed"),
            ErrorMessage = values.TryGetValue("--error-message", out string? error) ? int.Parse(error!, CultureInfo.InvariantCulture) : 0,
            BadTools = values.ContainsKey("--bad-tools"),
        };
    }
}
