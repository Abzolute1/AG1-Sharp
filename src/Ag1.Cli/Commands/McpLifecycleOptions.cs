using System.CommandLine;
using System.Globalization;
using Ag1.Contracts.Ipc;

namespace Ag1.Cli.Commands;

/// <summary>
/// The options of <c>ag1s mcp add</c> that set how long a server lives unused and its calls may take (audit 2026-12-02 T3):
/// <c>--idle</c>, <c>--call-timeout</c>, <c>--call-max</c>, and <c>--tool-timeout NAME=SECONDS</c> given again for each tool.
/// Each left out takes the Host's default; the Host checks the bounds.
/// </summary>
internal sealed class McpLifecycleOptions
{
    private readonly Option<int?> _idle = new("--idle") { Description = "Seconds a running server may stay unused before it is ended: 30 to 86400. Default 600." };
    private readonly Option<int?> _call = new("--call-timeout") { Description = "Seconds a call may go without word from the server; its progress starts this again. Default 60." };
    private readonly Option<int?> _max = new("--call-max") { Description = "Seconds any call may take, progress or not: at most 3600. Default 300." };
    private readonly Option<string[]> _tools = new("--tool-timeout") { Description = "A tool's own call timeout, as NAME=SECONDS. May be given again." };

    /// <summary>Adds the options to <paramref name="command"/>.</summary>
    public static McpLifecycleOptions AddTo(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var options = new McpLifecycleOptions();
        command.Options.Add(options._idle);
        command.Options.Add(options._call);
        command.Options.Add(options._max);
        command.Options.Add(options._tools);
        return options;
    }

    /// <summary>What was given, or null when nothing was; false, with the error written, when a tool's timeout is not NAME=SECONDS.</summary>
    public bool TryRead(CliContext context, ParseResult parsed, out McpLifecycleBody? lifecycle)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(parsed);
        lifecycle = null;
        var tools = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string given in parsed.GetValue(_tools) ?? [])
        {
            int equals = given.LastIndexOf('=');
            if (equals < 1 || !int.TryParse(given.AsSpan(equals + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int seconds))
            {
                context.Terminal.WriteError("ag1s: a tool's timeout is written NAME=SECONDS, for example --tool-timeout build=600.");
                return false;
            }

            tools[given[..equals]] = seconds;
        }

        int? idle = parsed.GetValue(_idle);
        int? call = parsed.GetValue(_call);
        int? max = parsed.GetValue(_max);
        if (idle is not null || call is not null || max is not null || tools.Count > 0)
        {
            lifecycle = new McpLifecycleBody(idle, call, max, tools.Count == 0 ? null : tools);
        }

        return true;
    }
}
