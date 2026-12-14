using System.CommandLine;

namespace Ag1.Probe;

/// <summary>
/// <c>ag1s-probe</c>: a program that is run inside a containment tier to find out what that tier really allows.
/// <c>run</c> attempts the forbidden actions of design spec P2.4 contract 9 and reports each result;
/// <c>check-grant</c> verifies a new workspace grant; <c>hang</c>, <c>handles</c> and <c>env</c> support the
/// launcher tests; <c>identity</c> is what <c>run</c> starts as its own child; <c>cleanup</c>, run outside any
/// container, removes profiles a killed test run left behind; <c>toolchain-sid</c> prints the toolchain capability's SID; <c>sandboxes</c> counts the sandboxes of the sign-in; <c>console-check</c> is the owner check's
/// console helper, for tests; <c>open-process</c> asks for the rights that run code in another process, and <c>exec</c>
/// starts a program as any program in a container would;
/// <c>stat</c>, <c>pipe</c>, <c>loopback</c> and <c>screen</c> measure what toolchains and a hostile program meet in a container.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        var root = new RootCommand("Find out what a containment tier really allows.");
        root.Subcommands.Add(RunCommand.Create());
        root.Subcommands.Add(IdentityCommand.Create());
        root.Subcommands.Add(CheckGrantCommand.Create());
        root.Subcommands.Add(HangCommand.Create());
        root.Subcommands.Add(HandlesCommand.Create());
        root.Subcommands.Add(EnvironmentCommand.Create());
        root.Subcommands.Add(CleanupCommand.Create());
        root.Subcommands.Add(HookWatchCommand.Create());
        root.Subcommands.Add(ToolchainSidCommand.Create());
        root.Subcommands.Add(SandboxesCommand.Create());
        root.Subcommands.Add(ConsoleCheckCommand.Create());
        root.Subcommands.Add(OpenProcessCommand.Create());
        root.Subcommands.Add(ExecCommand.Create());
        root.Subcommands.Add(StatCommand.Create());
        root.Subcommands.Add(PipeCommand.Create());
        root.Subcommands.Add(LoopbackCommand.Create());
        root.Subcommands.Add(ScreenCommand.Create());
        return root.Parse(args).Invoke();
    }
}
