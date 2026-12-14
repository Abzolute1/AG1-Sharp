using System.Globalization;
using System.Text.Json;
using Ag1.Mcp.Client;
using Ag1.Mcp.Wire;

namespace Ag1.Mcp.Trust;

/// <summary>
/// How long a registered server lives and its calls may take (audit 2026-12-02 T3), part of its definition and so of its identity:
/// the time a live server may stay unused before it is ended; each call's time limit, which the call's progress starts again; the
/// most any call may take, progress or not; and a limit of its own for some tools. A definition that gives the defaults writes
/// none of it, so a server registered before these existed keeps its identity.
/// </summary>
/// <param name="IdleSeconds">How long a live server may stay unused, 30 s to 24 h.</param>
/// <param name="CallSeconds">A call's time limit without word from the server, 1 s up to <paramref name="CallMaxSeconds"/>.</param>
/// <param name="CallMaxSeconds">The most a call may take, at most an hour.</param>
/// <param name="ToolSeconds">A tool's own time limit, by its name; each within the same bounds as <paramref name="CallSeconds"/>.</param>
public sealed record McpLifecycle(int IdleSeconds, int CallSeconds, int CallMaxSeconds, IReadOnlyDictionary<string, int> ToolSeconds)
{
    /// <summary>The idle time of a server whose registration says nothing: 10 minutes.</summary>
    public const int DefaultIdleSeconds = 600;

    /// <summary>The fewest seconds a server may be left unused.</summary>
    public const int MinIdleSeconds = 30;

    /// <summary>The most seconds a server may be left unused: a day.</summary>
    public const int MaxIdleSeconds = 24 * 60 * 60;

    /// <summary>The most tools that may have a time limit of their own.</summary>
    public const int MaxToolLimits = 64;

    /// <summary>What a registration that says nothing gives.</summary>
    public static McpLifecycle Default { get; } = new(DefaultIdleSeconds, (int)McpLimits.DefaultCallIdle.TotalSeconds, (int)McpLimits.DefaultCallMax.TotalSeconds, new Dictionary<string, int>(StringComparer.Ordinal));

    /// <summary>Whether this is <see cref="Default"/>, which is written as nothing.</summary>
    public bool IsDefault => IdleSeconds == DefaultIdleSeconds && CallSeconds == Default.CallSeconds && CallMaxSeconds == Default.CallMaxSeconds && ToolSeconds.Count == 0;

    /// <summary>How long the server may stay unused.</summary>
    public TimeSpan Idle => TimeSpan.FromSeconds(IdleSeconds);

    /// <summary>The timing of a call of <paramref name="tool"/>.</summary>
    public McpCallTiming TimingOf(string tool) =>
        new(TimeSpan.FromSeconds(ToolSeconds.TryGetValue(tool, out int own) ? own : CallSeconds), TimeSpan.FromSeconds(CallMaxSeconds));

    /// <summary>Why these numbers cannot be registered, or null when they can.</summary>
    public string? Refusal()
    {
        int max = (int)McpLimits.MaxCallTimeout.TotalSeconds;
        if (IdleSeconds is < MinIdleSeconds or > MaxIdleSeconds)
        {
            return "A server's idle time is 30 seconds to 24 hours.";
        }

        if (CallMaxSeconds < 1 || CallMaxSeconds > max || CallSeconds < 1 || CallSeconds > CallMaxSeconds)
        {
            return "A call's time limit is at least 1 second and at most its maximum, and the maximum at most 3600 seconds.";
        }

        return ToolSeconds.Count > MaxToolLimits || ToolSeconds.Any(tool => tool.Key.Length is 0 or > McpLimits.MaxToolNameLength || tool.Value < 1 || tool.Value > CallMaxSeconds)
            ? "A tool's own time limit names the tool and is at least 1 second and at most the call maximum; at most 64 tools have one."
            : null;
    }

    /// <summary>Writes the member <c>lifecycle</c>, unless this is the default.</summary>
    public void WriteTo(Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (IsDefault)
        {
            return;
        }

        writer.WriteStartObject("lifecycle");
        writer.WriteNumber("callMaxSeconds", CallMaxSeconds);
        writer.WriteNumber("callSeconds", CallSeconds);
        writer.WriteNumber("idleSeconds", IdleSeconds);
        writer.WriteStartObject("toolSeconds");
        foreach (KeyValuePair<string, int> tool in ToolSeconds.OrderBy(static tool => tool.Key, StringComparer.Ordinal))
        {
            writer.WriteNumber(tool.Key, tool.Value);
        }

        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    /// <summary>The lifecycle a stored definition gives, the default when it gives none.</summary>
    /// <exception cref="FormatException">It gives one that cannot be registered.</exception>
    public static McpLifecycle Read(JsonElement definition)
    {
        if (!definition.TryGetProperty("lifecycle", out JsonElement given))
        {
            return Default;
        }

        var tools = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (JsonProperty tool in given.GetProperty("toolSeconds").EnumerateObject())
        {
            tools[tool.Name] = tool.Value.GetInt32();
        }

        var read = new McpLifecycle(given.GetProperty("idleSeconds").GetInt32(), given.GetProperty("callSeconds").GetInt32(), given.GetProperty("callMaxSeconds").GetInt32(), tools);
        return read.Refusal() is { } refusal ? throw new FormatException(refusal) : read;
    }

    /// <summary>The words a registration's question shows of it.</summary>
    public string Describe() => string.Create(
        CultureInfo.InvariantCulture,
        $"ended after {IdleSeconds} s unused; a call may go {CallSeconds} s without word (progress starts it again) and take at most {CallMaxSeconds} s")
        + (ToolSeconds.Count == 0 ? string.Empty : "; own limits: " + string.Join(", ", ToolSeconds.OrderBy(static tool => tool.Key, StringComparer.Ordinal).Select(static tool => tool.Key + " " + tool.Value.ToString(CultureInfo.InvariantCulture) + " s")));
}
