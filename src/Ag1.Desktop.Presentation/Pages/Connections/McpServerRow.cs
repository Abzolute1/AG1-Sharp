using System.Globalization;
using Ag1.Contracts.Ipc;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// One MCP server of Connections → MCP servers: its name, how it runs (a program on this PC or an address), whether it is on, its tools'
/// count; opened in place, what runs and what it may reach, its tools, Test with the result in words, its error output, and Remove with a
/// question first. Everything shown is the Host's answer.
/// </summary>
public sealed partial class McpServerRow : ObservableObject
{
    public McpServerRow(McpServerBody body)
    {
        ArgumentNullException.ThrowIfNull(body);
        Body = body;
    }

    /// <summary>What <c>mcp.list</c> said of it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Line), nameof(Count), nameof(Tools), nameof(Command), nameof(Reach), nameof(InUse), nameof(AccessibleName))]
    public partial McpServerBody Body { get; set; }

    /// <summary>Whether it is open in place.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial bool IsOpen { get; set; }

    /// <summary>Whether a test runs now.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TestWords), nameof(TestTone))]
    public partial bool IsTesting { get; set; }

    /// <summary>Whether its error output is being read.</summary>
    [ObservableProperty]
    public partial bool IsReading { get; set; }

    /// <summary>Whether Remove waits for its confirmation.</summary>
    [ObservableProperty]
    public partial bool IsRemoving { get; set; }

    /// <summary>The last test's answer; null before any.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TestWords), nameof(TestTone), nameof(Count), nameof(Tools), nameof(ErrorText))]
    public partial McpTestResultBody? LastTest { get; set; }

    /// <summary>Why a test could not be sent or was refused, in plain words; empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TestWords), nameof(TestTone))]
    public partial string TestProblem { get; set; } = string.Empty;

    /// <summary>What its live instances wrote on their error output, newest last; null before it was read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ErrorText), nameof(ErrorWords))]
    public partial string? LiveErrors { get; set; }

    /// <summary>The granted folder a program is tested in, by its place in the page's folders.</summary>
    [ObservableProperty]
    public partial int FolderIndex { get; set; }

    partial void OnFolderIndexChanged(int value) => ClearTest();

    internal void ClearTest() => (LastTest, TestProblem) = (null, string.Empty);

    /// <summary>Its name, its key.</summary>
    public string Name => Body.Name;

    /// <summary>Two letters for its tile until its logo arrives, or when it has none: "CO" for <c>context7</c>, "CD" for <c>chrome-devtools</c>.</summary>
    public string Initials
    {
        get
        {
            string[] words = Name.Split([' ', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries).Where(static word => char.IsLetterOrDigit(word[0])).ToArray();
            string letters = words.Length switch
            {
                0 => "?",
                1 => words[0].Length > 1 ? words[0][..2] : words[0],
                _ => string.Concat(words[0][..1], words[1][..1]),
            };
            return letters.ToUpperInvariant();
        }
    }

    /// <summary>Whether it is a program the Host starts on this PC, not an address it reaches.</summary>
    public bool IsProgram => string.Equals(Body.Transport, "stdio", StringComparison.Ordinal);

    /// <summary>Whether it may be started: false once it was removed or its program changed.</summary>
    public bool IsOn => Body.Enabled;

    /// <summary>The quiet line under its name: how it runs, and what.</summary>
    public IReadOnlyList<string> Line => [IsProgram ? "A program on this PC" : "An address", Target, .. IsOn ? Array.Empty<string>() : ["Turned off"]];

    /// <summary>Its tools' count, at the right: those a test that worked listed, or those approved.</summary>
    public string Count => (LastTest is { Ok: true } test ? test.Tools.Count : Body.Tools.Count) switch
    {
        0 => "No tools",
        1 => "1 tool",
        int many => many.ToString(CultureInfo.InvariantCulture) + " tools",
    };

    /// <summary>Its tools: as the last test that worked listed them, or as approved.</summary>
    public IReadOnlyList<McpToolLine> Tools => LastTest is { Ok: true } test
        ? [.. test.Tools.Select(McpToolLine.Of)]
        : [.. Body.Tools.Select(McpToolLine.Of)];

    /// <summary>What runs: the program and its arguments, or the address.</summary>
    public string Command => IsProgram ? Before(Runs, ", contained in ") : Between(Runs, "https requests to ", " through ");

    /// <summary>What it may reach, in words.</summary>
    public string Reach => Body.Tier switch
    {
        "T1" => "Reads the folder it works in. It changes nothing there and has no internet.",
        "T2" => "Reads and changes the folder it works in. It has no internet.",
        "T3" => "It was added with internet access, which a program no longer gets. Add it again to use it.",
        _ when !IsProgram => "Only its own address, through AG1 Sharp's own connection.",
        _ => string.Empty,
    };

    /// <summary>Where it runs now.</summary>
    public string InUse => Body.LiveSessions switch
    {
        0 => "Not running now",
        1 => "Running in 1 session",
        int many => "Running in " + many.ToString(CultureInfo.InvariantCulture) + " sessions",
    };

    /// <summary>The last test in words: worked with its times, or what went wrong; empty before any.</summary>
    public string TestWords =>
        IsTesting ? "Testing…"
        : TestProblem.Length > 0 ? TestProblem
        : LastTest is not { } test ? string.Empty
        : Said(test);

    /// <summary>A test's answer in words: worked with its times, or what went wrong.</summary>
    public static string Said(McpTestResultBody test)
    {
        ArgumentNullException.ThrowIfNull(test);
        return test.Ok
            ? $"Worked. It started in {Seconds(test.StartMilliseconds)} and listed {Plural(test.Tools.Count, "tool")} in {Seconds(test.ListMilliseconds)}."
            : "Did not work. " + Reason(test);
    }

    /// <summary>How the test's words read: quiet when it worked, plain with the outline mark when it did not.</summary>
    public StateTone TestTone => IsTesting || (LastTest is null && TestProblem.Length == 0) ? StateTone.None
        : LastTest is { Ok: true } && TestProblem.Length == 0 ? StateTone.Fine
        : StateTone.Problem;

    /// <summary>Its error output to show: its live instances', or the last test's when none runs; empty when there is none.</summary>
    public string ErrorText => LiveErrors is { Length: > 0 } live ? live : LastTest?.Stderr.TrimEnd() ?? string.Empty;

    /// <summary>What the error output's place says when there is none, or where it comes from.</summary>
    public string ErrorWords =>
        LiveErrors is { Length: > 0 } ? "What it wrote while running, newest last."
        : LastTest is { Stderr.Length: > 0 } ? "What it wrote during the last test, newest last."
        : "Nothing written yet. Its error output shows here while it runs in a session, and after a test.";

    /// <summary>The automation id of its row.</summary>
    public string AutomationId => "mcp.server." + Name;

    /// <summary>What a screen reader says for its row.</summary>
    public string AccessibleName => Name + ", " + string.Join(", ", Line) + ", " + Count + (IsOpen ? ", open" : string.Empty);

    private string Runs => Body.Runs ?? string.Empty;

    private string Target
    {
        get
        {
            string command = Command;
            if (!IsProgram)
            {
                return Uri.TryCreate(command, UriKind.Absolute, out Uri? address) ? address.Host : command;
            }

            string program = command.StartsWith('"') && command.IndexOf('"', 1) is int end and > 0 ? command[1..end] : command.Split(' ')[0];
            return Path.GetFileName(program);
        }
    }

    /// <summary>The failure's own words, without the code the Host adds for its log.</summary>
    private static string Reason(McpTestResultBody test)
    {
        string summary = test.Summary;
        int at = test.FailedAt is { } step ? summary.IndexOf("It failed at " + step + ": ", StringComparison.Ordinal) : -1;
        string reason = at >= 0 ? summary[(at + ("It failed at " + test.FailedAt + ": ").Length)..] : summary;
        if (test.ErrorCode is { } code && reason.EndsWith(" (" + code + ")", StringComparison.Ordinal))
        {
            reason = reason[..^(code.Length + 3)];
        }

        reason = reason.Trim().TrimEnd('.');
        return reason.Length == 0 ? "It gave no reason." : char.ToUpperInvariant(reason[0]) + reason[1..] + ".";
    }

    private static string Seconds(long milliseconds) =>
        (milliseconds / 1000.0).ToString(milliseconds < 10_000 ? "0.##" : "0", CultureInfo.InvariantCulture) + "s";

    private static string Plural(int count, string word) => count.ToString(CultureInfo.InvariantCulture) + " " + word + (count == 1 ? string.Empty : "s");

    private static string Before(string text, string marker) => text.LastIndexOf(marker, StringComparison.Ordinal) is int at and >= 0 ? text[..at] : text;

    private static string Between(string text, string start, string end)
    {
        int from = text.IndexOf(start, StringComparison.Ordinal);
        if (from < 0)
        {
            return text;
        }

        from += start.Length;
        int to = text.IndexOf(end, from, StringComparison.Ordinal);
        return to < 0 ? text[from..] : text[from..to];
    }
}
