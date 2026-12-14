using System.CommandLine;
using Ag1.Security.Windows.Ipc;

namespace Ag1.Probe;

/// <summary>
/// <c>console-check --pid &lt;id&gt;</c>: the console helper of the owner check (design spec revision 19,
/// S-P3-43), the same code the Host runs as <c>ag1s-host --console-check</c>, so that tests can start it as a
/// native program: exit 0 when the process's console has a window, 1 when it has a console without one, 2 when
/// there is no console to attach to.
/// </summary>
internal static class ConsoleCheckCommand
{
    public static Command Create()
    {
        var pid = new Option<int>("--pid") { Description = "The process whose console to look at.", Required = true };
        var command = new Command("console-check", "Report whether a process's console has a window.");
        command.Options.Add(pid);
        command.SetAction(parseResult => ConsoleWindowCheck.Run(parseResult.GetValue(pid)));
        return command;
    }
}
