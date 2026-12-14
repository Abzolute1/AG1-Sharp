using System.CommandLine;
using Ag1.Security.Windows.Grants;

namespace Ag1.Probe;

/// <summary>
/// <c>toolchain-sid</c>: prints the SID Windows derives for the toolchain capability, the one the installation's
/// <c>contained\</c> directory is readable for. It reads nothing and changes nothing. The gate asks it, so that it
/// can give the published installation's <c>contained\</c> its entry where the entry is missing (design spec
/// revision 19, S-P3-32).
/// </summary>
internal static class ToolchainSidCommand
{
    public static Command Create()
    {
        var command = new Command("toolchain-sid", "Print the SID of the toolchain capability.");
        command.SetAction(_ =>
        {
            Console.Out.WriteLine(ContainedExecutables.Sid);
            return 0;
        });
        return command;
    }
}
