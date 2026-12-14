namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The words Models → Defaults, Working memory and Agents, and Access share: why a window that is not the owner's only looks, when a
/// change takes effect, and where a model runs.
/// </summary>
public static class BehaviourWords
{
    /// <summary>Why nothing on the page can be changed in this window.</summary>
    public const string NotOwner = "This window can look but not change these settings. They are changed from the window AG1 Sharp opened for you.";

    /// <summary>The quiet word after a change that a session takes at its next message.</summary>
    public const string NextMessage = "Saved. It applies from the next message.";

    /// <summary>Where a profile's model runs, as a row's line says it: "Anthropic · in the cloud", "runs on this PC".</summary>
    public static IReadOnlyList<string> Where(Contracts.Ipc.ModelProfileBody profile, string provider)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.Local)
        {
            return ["Runs on this PC"];
        }

        return profile.Private == true ? ["Runs on your own network"] : [provider, "in the cloud"];
    }

    /// <summary>Joins <paramref name="parts"/> as the rows' muted lines do, with quiet separators.</summary>
    public static string Line(IEnumerable<string> parts) => string.Join(" · ", parts.Where(static part => part.Length > 0));

    /// <summary>"A", "A and B", "A, B and C".</summary>
    public static string List(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return names.Count switch
        {
            0 => string.Empty,
            1 => names[0],
            _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
        };
    }
}
