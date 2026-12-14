using System.CommandLine;

namespace Ag1.JournalTool;

/// <summary>
/// <c>ag1s-journal</c>: read-only inspection and verification of a journal directory, plus a self-test.
/// Commands: <c>verify</c>, <c>dump</c>, <c>stats</c>, <c>selftest</c>, and <c>salvage</c>, the one that writes: it rebuilds a
/// damaged journal (audit J1). <c>--version</c> prints the build version.
/// </summary>
internal static class Program
{
    private static Task<int> Main(string[] args)
    {
        var verbose = new Option<bool>("--verbose") { Description = "Write progress to standard error.", Recursive = true };
        var root = new RootCommand("Inspect, verify and salvage an AG1 Sharp journal.");
        root.Options.Add(verbose);
        root.Subcommands.Add(VerifyCommand.Create(verbose));
        root.Subcommands.Add(DumpCommand.Create());
        root.Subcommands.Add(StatsCommand.Create());
        root.Subcommands.Add(SelfTestCommand.Create(verbose));
        root.Subcommands.Add(SalvageCommand.Create());
        return root.Parse(args).InvokeAsync();
    }
}
