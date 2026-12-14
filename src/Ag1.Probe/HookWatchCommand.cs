using System.CommandLine;
using Ag1.Probe.Run;

namespace Ag1.Probe;

/// <summary>
/// <c>hookwatch --ms &lt;n&gt;</c>: registers the same low-level mouse hook as probe P6, prints <c>WATCHING</c> with
/// the status of the registration, keeps the hook for the given time and prints how often it was called. Run
/// outside every tier it is the control of P6: there the hook must hear the pointer moves the Host makes, or the
/// silence inside a tier would prove nothing (design spec P2.4 contract 9).
/// </summary>
internal static class HookWatchCommand
{
    public static Command Create()
    {
        var milliseconds = new Option<int>("--ms") { Description = "How long the hook stays in place.", Required = true };
        var command = new Command("hookwatch", "Register a low-level mouse hook and count how often it is called.");
        command.Options.Add(milliseconds);
        command.SetAction(parseResult => Run(parseResult.GetValue(milliseconds)));
        return command;
    }

    private static int Run(int milliseconds)
    {
        (uint _, int events) = DesktopProbes.WatchHook(milliseconds, static status =>
        {
            Console.Out.WriteLine($"WATCHING {status}");
            Console.Out.Flush();
        });
        Console.Out.WriteLine($"EVENTS {events}");
        return 0;
    }
}
