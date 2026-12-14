namespace Ag1.Cli.Setup;

/// <summary>
/// Where <see cref="SetupRun"/> writes what it did and why it stopped: the terminal for <c>ag1s setup</c>, the window's model for
/// the setup program (<c>ag1s-setup.exe</c>, which compiles this folder too). The words are the same in both.
/// </summary>
internal interface ISetupOutput
{
    /// <summary>Writes text to standard output exactly as given. Only text the client itself composed is ever passed here raw.</summary>
    void Write(string text);

    /// <summary>Writes a line to standard error.</summary>
    void WriteError(string text);
}
