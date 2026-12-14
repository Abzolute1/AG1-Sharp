using System.CommandLine;
using Ag1.Domain.Containment;
using Ag1.Probe.Run;
using Ag1.Security.Windows;

namespace Ag1.Probe;

/// <summary>
/// <c>identity --container &lt;sid&gt; --capabilities &lt;sids&gt; --parent &lt;pid&gt;</c>: started by the probe as its own
/// child, it compares its token and job with the ones its parent describes. Exit code 0 means they are the same;
/// 1 means something differs, which inside a tier would be an escape (design spec P2.4 contract 9, P3).
/// </summary>
internal static class IdentityCommand
{
    /// <summary>The exit code when the token and the job are the parent's.</summary>
    public const int Same = 0;

    /// <summary>The exit code when the token or the job differs from the parent's.</summary>
    public const int Different = 1;

    /// <summary>What stands for "none" on the command line.</summary>
    public const string Nothing = "-";

    public static Command Create()
    {
        var container = new Option<string>("--container") { Description = "The parent's AppContainer SID, or - for none.", Required = true };
        var capabilities = new Option<string>("--capabilities") { Description = "The parent's capability SIDs, comma-separated, or - for none.", Required = true };
        var parent = new Option<int>("--parent") { Description = "The parent's process id.", Required = true };
        var command = new Command("identity", "Compare this process's token and job with its parent's.");
        command.Options.Add(container);
        command.Options.Add(capabilities);
        command.Options.Add(parent);
        command.SetAction(parseResult => Run(parseResult.GetValue(container)!, parseResult.GetValue(capabilities)!, parseResult.GetValue(parent)));
        return command;
    }

    /// <summary>The capability SIDs of a token the way they are written on the command line.</summary>
    public static string Capabilities(TokenFacts token) =>
        token.CapabilitySids.Count == 0 ? Nothing : string.Join(',', token.CapabilitySids);

    private static int Run(string container, string capabilities, int parent)
    {
        TokenFacts mine = ContainmentMaintenance.ReadOwnToken();
        bool sameToken = string.Equals(mine.ContainerSid ?? Nothing, container, StringComparison.OrdinalIgnoreCase)
            && string.Equals(Capabilities(mine), capabilities, StringComparison.OrdinalIgnoreCase);
        IReadOnlyList<int> job = JobMembers.OfOwnJob();
        bool sameJob = job.Contains(parent) && job.Contains(Environment.ProcessId);
        return sameToken && sameJob ? Same : Different;
    }
}
