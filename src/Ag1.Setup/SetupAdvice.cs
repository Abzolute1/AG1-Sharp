using Ag1.Cli.Setup;

namespace Ag1.Setup;

/// <summary>
/// What the person can do after a failure, by the step it stopped at: before the swap, that the installed version was not touched
/// and what to close; after it, that the program is whole and which one item running setup again adds.
/// </summary>
internal static class SetupAdvice
{
    /// <summary>The advice for a failure at <paramref name="failed"/>, given its <paramref name="reason"/>.</summary>
    public static string For(SetupStep failed, SetupFacts facts, string reason)
    {
        string untouched = facts.Existing ? "The installed version was not touched. " : string.Empty;
        return failed switch
        {
            SetupStep.CheckWindows when facts.OsBuild < SetupLayout.MinimumOsBuild => "Update Windows to Windows 11 version 23H2 or later, then run setup again.",
            SetupStep.CheckWindows when reason.Contains("is running from", StringComparison.Ordinal) => "Close AG1 Sharp and any terminal running ag1s, then try again.",
            SetupStep.CheckWindows when reason.Contains("is a link", StringComparison.Ordinal) => "Remove the link, or move what it points to, then run setup again.",
            SetupStep.CheckWindows => "Run setup from the folder you extracted the release to.",
            SetupStep.VerifyPayload => "The release is damaged or was changed after it was made. Extract it again from the file you downloaded, then run setup again.",
            SetupStep.CopyFiles or SetupStep.AllowContained => untouched + "Close any program that may be using the release's files, then try again.",
            SetupStep.PlaceFiles => untouched + "Close AG1 Sharp and any program using files in its folder, such as an editor or a terminal opened there, then try again.",
            SetupStep.AddToPath => "AG1 Sharp itself is installed and whole; only ag1s on your PATH is missing. Running setup again adds it.",
            SetupStep.RegisterApp => "AG1 Sharp itself is installed and whole; only its entry in Settings, Apps is missing. Running setup again adds it.",
            _ => "AG1 Sharp itself is installed and whole; only its Start menu shortcut is missing. Running setup again adds it; AG1 starts from ag1s-desktop.exe in its folder meanwhile.",
        };
    }
}
