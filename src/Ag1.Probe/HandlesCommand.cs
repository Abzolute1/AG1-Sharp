using System.CommandLine;
using Windows.Win32;
using Windows.Win32.Storage.FileSystem;
using Windows.Win32.System.Console;

namespace Ag1.Probe;

/// <summary>
/// <c>handles</c>: reports what kind of object each of the three standard handles is. A contained child must
/// find three pipes there: the only handles it inherits (design spec AC-2.05). Exit code 0 means it did.
/// </summary>
/// <remarks>
/// The probe does not test other handle values. A process in an AppContainer is terminated by the operating
/// system the moment it references a handle value that is not its own, so that no other handle arrived is
/// proven from the outside instead, by what happens to a pipe when the Host lets go of its end.
/// </remarks>
internal static class HandlesCommand
{
    public static Command Create()
    {
        var command = new Command("handles", "Report the kind of each standard handle.");
        command.SetAction(_ => Run());
        return command;
    }

    private static int Run()
    {
        (string Name, STD_HANDLE Which)[] standard =
        [
            ("in", STD_HANDLE.STD_INPUT_HANDLE),
            ("out", STD_HANDLE.STD_OUTPUT_HANDLE),
            ("err", STD_HANDLE.STD_ERROR_HANDLE),
        ];
        int pipes = 0;
        foreach ((string name, STD_HANDLE which) in standard)
        {
            FILE_TYPE type = PInvoke.GetFileType(PInvoke.GetStdHandle(which));
            pipes += type == FILE_TYPE.FILE_TYPE_PIPE ? 1 : 0;
            Console.Out.WriteLine($"STANDARD {name} {type}");
        }

        return pipes == standard.Length ? 0 : 1;
    }
}
