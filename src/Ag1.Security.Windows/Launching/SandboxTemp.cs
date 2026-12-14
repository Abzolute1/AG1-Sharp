using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;

namespace Ag1.Security.Windows.Launching;

/// <summary>
/// How deep below the data folder a contained process's temporary folder lies, and the longest data folder that leaves it usable (the
/// second live campaign of 2026-12-04, row D-P8-84). Windows itself sets a contained process's <c>TEMP</c> to
/// <c>&lt;LOCALAPPDATA&gt;\Packages\&lt;container&gt;\AC\Temp</c>, and <c>LOCALAPPDATA</c> lies in the session's scratch directory, so the
/// folder is about 140 characters below the data folder. Past 260 characters every Windows PowerShell command hangs until it is stopped,
/// and many programs cannot name a file below a folder near that length. The layout cannot be made shorter without moving the scratch
/// directory out of the data folder, where nothing else could see it, so a data folder that is too long is refused when the Host starts.
/// </summary>
public static class SandboxTemp
{
    /// <summary>The longest temporary folder a contained process is given: 260 less room for the names of files below it.</summary>
    public const int MaxTempChars = 240;

    /// <summary>How many characters a contained process's temporary folder adds to the data folder's path.</summary>
    public static int Depth { get; } = Deepest();

    /// <summary>The longest data folder path, in characters, that the Host accepts.</summary>
    public static int MaxDataChars => MaxTempChars - Depth;

    /// <summary>The sentence that refuses <paramref name="dataDirectory"/>, or null when its path is short enough.</summary>
    public static string? Refusal(string dataDirectory)
    {
        ArgumentNullException.ThrowIfNull(dataDirectory);
        int length = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDirectory)).Length;
        return length > MaxDataChars
            ? $"The data folder's path has {length} characters and programs in the sandbox stop working when it has more than {MaxDataChars}, so choose a data folder with a shorter path."
            : null;
    }

    /// <summary>Throws <see cref="ErrorCodes.ContainmentSetupFailed"/> with <see cref="Refusal"/>'s sentence when <paramref name="dataDirectory"/> is too long.</summary>
    public static void Require(string dataDirectory)
    {
        if (Refusal(dataDirectory) is { } tooLong)
        {
            throw new Ag1Exception(ErrorCodes.ContainmentSetupFailed, tooLong);
        }
    }

    /// <summary>The temporary folder's depth below the data folder for the longest of the containers, laid out as a launch lays it out.</summary>
    private static int Deepest()
    {
        string session = SessionId.FromValue(UInt128.MaxValue).ToString();
        string stem = CapabilityNames.ContainerStem(UInt128.MaxValue);
        (ContainmentTier, ContainerRole)[] containers = [(ContainmentTier.ReadOnly, ContainerRole.Tier), (ContainmentTier.Write, ContainerRole.Tier), (ContainmentTier.WriteNet, ContainerRole.Tier), (ContainmentTier.Write, ContainerRole.Verifier)];
        return containers.Max(one => SessionScratch.ContainerTemp(
            SessionScratch.LocalOf(Path.Combine("\\", "sessions", session, SessionScratch.DirectoryName(one.Item1, one.Item2))),
            CapabilityNames.ContainerProfile(stem, one.Item1, one.Item2)).Length);
    }
}
