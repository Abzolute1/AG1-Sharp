using System.Globalization;
using Ag1.Cli.Setup;

namespace Ag1.Setup;

/// <summary>
/// The setup program run where it can change nothing of the user's (the window's pictures and its own tests): set only by the command
/// line, <c>ag1s-setup.exe --sandbox &lt;full path&gt;</c>, never by the environment, so that a person who double-clicks the program can
/// never land in a sandbox that installs nothing. In one, every root is a folder inside that one (<see cref="SandboxSetupMachine"/>), no
/// registry value is read or written and no process is started. Only in a sandbox are the rig's other arguments read
/// (<c>--sandbox-theme</c>, <c>-scale</c>, <c>-art</c>, <c>-fail</c>, <c>-hold</c>, <c>-go</c>): the theme and the display scale to
/// draw at, the art to show, a step to fail at, and a point to hold at until the rig says go. Outside one, none of them is.
/// </summary>
/// <param name="Root">The sandbox's folder.</param>
internal sealed record SetupSandbox(string Root)
{
    /// <summary>The argument that names the sandbox.</summary>
    public const string Argument = "--sandbox";

    /// <summary>The length of the reason a <c>long</c> failure gives, to show that no reason is ever cut off.</summary>
    public const int LongReason = 600;

    /// <summary><c>dark</c> or <c>light</c>: the theme drawn in, instead of Windows' own.</summary>
    public string? Theme { get; init; }

    /// <summary>The whole display scale drawn at, 1 to 2, the display's own included: emulated over it as the desktop's interface size is.</summary>
    public double Scale { get; init; } = 1;

    /// <summary>The art shown, by its name, instead of the one chosen.</summary>
    public string? Art { get; init; }

    /// <summary>
    /// A failure to cause: <c>windows</c> (an older Windows), <c>copy</c> (a file in use once three are copied), <c>long</c> (the same,
    /// with a reason of <see cref="LongReason"/> characters) or <c>shortcut</c> (the desktop does not make it). A damaged release and a
    /// running program are made by the rig itself, in the sandbox's folders.
    /// </summary>
    public string? Fail { get; init; }

    /// <summary>Where to hold until <see cref="Go"/> is signalled: a step's name (<c>CopyFiles</c>), or <c>CopyFiles:3</c> after three files.</summary>
    public string? Hold { get; init; }

    /// <summary>The name of the event the rig signals to let a held install go on.</summary>
    public string? Go { get; init; }

    /// <summary>The release being installed.</summary>
    public string Release => Path.Combine(Root, "release");

    /// <summary>The sandbox <paramref name="arguments"/> name (the process's command line, the program's own path first), or null.</summary>
    public static SetupSandbox? FromArguments(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        string? Value(string name)
        {
            for (int index = 1; index < arguments.Count - 1; index++)
            {
                if (string.Equals(arguments[index], name, StringComparison.Ordinal))
                {
                    return arguments[index + 1];
                }
            }

            return null;
        }

        string? root = Value(Argument);
        if (string.IsNullOrEmpty(root) || !Path.IsPathFullyQualified(root))
        {
            return null;
        }

        return new SetupSandbox(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)))
        {
            Theme = Value(Argument + "-theme"),
            Scale = double.TryParse(Value(Argument + "-scale"), NumberStyles.Float, CultureInfo.InvariantCulture, out double scale) ? Math.Clamp(scale, 1, 2) : 1,
            Art = Value(Argument + "-art"),
            Fail = Value(Argument + "-fail"),
            Hold = Value(Argument + "-hold"),
            Go = Value(Argument + "-go"),
        };
    }

    /// <summary>The sandbox's machine.</summary>
    public SandboxSetupMachine Machine() => new(this);

    /// <summary>What the install reports, held and failed as this sandbox says, then passed on to <paramref name="inner"/>.</summary>
    public ISetupProgress Pace(ISetupProgress inner) => new SandboxPacer(this, inner);
}
