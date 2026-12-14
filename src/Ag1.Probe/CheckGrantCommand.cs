using System.CommandLine;

namespace Ag1.Probe;

/// <summary>
/// <c>check-grant --file &lt;path&gt;</c>: tries to read the file and to create a file beside it. The exit code is
/// 10, plus 1 when the read succeeded, plus 2 when the write succeeded; so a read-only tier must give 11 and a
/// write tier 13 (design spec P2.4 contract 3 step 6).
/// </summary>
internal static class CheckGrantCommand
{
    private const int Base = 10;

    public static Command Create()
    {
        var file = new Option<string>("--file") { Description = "The canary file inside the workspace.", Required = true };
        var command = new Command("check-grant", "Report whether a workspace file can be read and written.");
        command.Options.Add(file);
        command.SetAction(parseResult => Run(parseResult.GetValue(file)!));
        return command;
    }

    private static int Run(string file)
    {
        int result = Base;
        if (Attempt(() => File.ReadAllBytes(file)))
        {
            result += 1;
        }

        string beside = file + ".w";
        if (Attempt(() => File.WriteAllText(beside, "w")))
        {
            Attempt(() => File.Delete(beside));
            result += 2;
        }

        return result;
    }

    private static bool Attempt(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }
}
