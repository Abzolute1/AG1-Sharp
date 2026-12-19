namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// A command said plainly when the model gave no description of its own (the owner's step list of 2026-12-03: "each row a plain
/// sentence"): the common commands of a developer's day by what they do ("Ran the tests", "Checked the working tree"), any other by
/// its own words, cut to one line ("Ran npm run lint"). Only the command's first words are read; nothing is run or trusted.
/// </summary>
internal static class CommandWords
{
    private const int Longest = 96;

    /// <summary>What the commands that start with these words do, in the past and while running.</summary>
    private static readonly (string[] Words, string Done, string Running)[] Known =
    [
        (["dotnet", "test"], "Ran the tests", "Running the tests"),
        (["dotnet", "build"], "Built the project", "Building the project"),
        (["dotnet", "restore"], "Restored the packages", "Restoring the packages"),
        (["dotnet", "format"], "Formatted the code", "Formatting the code"),
        (["dotnet", "run"], "Ran the program", "Running the program"),
        (["npm", "test"], "Ran the tests", "Running the tests"),
        (["npm", "run", "test"], "Ran the tests", "Running the tests"),
        (["npm", "run", "build"], "Built the project", "Building the project"),
        (["npm", "install"], "Installed the packages", "Installing the packages"),
        (["npm", "ci"], "Installed the packages", "Installing the packages"),
        (["cargo", "test"], "Ran the tests", "Running the tests"),
        (["cargo", "build"], "Built the project", "Building the project"),
        (["pytest"], "Ran the tests", "Running the tests"),
        (["git", "status"], "Checked the working tree", "Checking the working tree"),
        (["git", "diff"], "Looked at the changes", "Looking at the changes"),
        (["git", "log"], "Read the history", "Reading the history"),
        (["git", "show"], "Looked at a commit", "Looking at a commit"),
        (["git", "branch"], "Listed the branches", "Listing the branches"),
        (["git", "add"], "Staged changes", "Staging changes"),
        (["git", "commit"], "Made a commit", "Making a commit"),
        (["get-childitem"], "Listed files", "Listing files"),
        (["dir"], "Listed files", "Listing files"),
        (["ls"], "Listed files", "Listing files"),
        (["get-content"], "Read a file", "Reading a file"),
        (["cat"], "Read a file", "Reading a file"),
        (["type"], "Read a file", "Reading a file"),
        (["select-string"], "Searched the files", "Searching the files"),
        (["rg"], "Searched the files", "Searching the files"),
        (["grep"], "Searched the files", "Searching the files"),
    ];

    /// <summary>A short label for a folded command. Unknown, compound and multiline commands stay generic.</summary>
    internal static string? Activity(string command, bool running = false)
    {
        if (command.AsSpan().ContainsAny("\r\n;&|".AsSpan()))
        {
            return null;
        }

        string[] words = command.Split(' ', 4, StringSplitOptions.RemoveEmptyEntries);
        var match = Known.FirstOrDefault(item => StartsWith(words, item.Words));
        return running ? match.Running : match.Done;
    }

    private static bool StartsWith(string[] words, string[] known) =>
        words.Length >= known.Length && known.Select((word, index) => string.Equals(words[index], word, StringComparison.OrdinalIgnoreCase)).All(static same => same);

    /// <summary>The command <paramref name="command"/>, said plainly; while <paramref name="running"/>, in the present.</summary>
    public static string Of(string command, bool running)
    {
        string line = command.ReplaceLineEndings("\n").Split('\n')[0].Trim();
        if (line.Length == 0)
        {
            return running ? "Running a command" : "Ran a command";
        }

        string[] words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach ((string[] known, string done, string doing) in Known)
        {
            if (StartsWith(words, known))
            {
                return running ? doing : done;
            }
        }

        string shown = line.Length <= Longest ? line : line[..(Longest - 1)] + "…";
        bool more = command.ReplaceLineEndings("\n").Trim().Contains('\n', StringComparison.Ordinal);
        return (running ? "Running " : "Ran ") + shown + (more ? " and more" : string.Empty);
    }
}
