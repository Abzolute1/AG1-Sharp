using System.Text.RegularExpressions;
using Ag1.Testing;

namespace Ag1.Domain.Tests.Containment;

/// <summary>
/// Nothing of AG1's is put on the clipboard of the window station the containers run on (2026-12-03). That station is the sign-in's
/// shared service station, its clipboard shared with every other program's sandbox on it, and the Host steps onto it for a moment
/// when it creates the containers' desktop. Only the desktop app, which runs on the user's own station and copies what the user asks
/// it to, and the probe that tries to read the clipboard from inside a container, may use a clipboard at all.
/// </summary>
public sealed partial class ClipboardSourceTests
{
    private static readonly string[] MayUseTheClipboard = ["src/Ag1.Desktop/", "src/Ag1.Desktop.Presentation/", "src/Ag1.Probe/"];

    [Fact]
    public void Only_the_desktop_app_and_the_probe_touch_a_clipboard()
    {
        string[] touching = [.. Directory.EnumerateFiles(RepositoryPaths.Source(), "*.cs", SearchOption.AllDirectories)
            .Select(static path => (Relative: Path.GetRelativePath(RepositoryPaths.Root, path).Replace('\\', '/'), Path: path))
            .Where(static file => !file.Relative.Contains("/obj/", StringComparison.Ordinal) && !file.Relative.Contains("/bin/", StringComparison.Ordinal))
            .Where(static file => !MayUseTheClipboard.Any(allowed => file.Relative.StartsWith(allowed, StringComparison.Ordinal)))
            .Where(static file => ClipboardCall().IsMatch(File.ReadAllText(file.Path)))
            .Select(static file => file.Relative)];

        Assert.True(touching.Length == 0, "these touch a clipboard: " + string.Join(", ", touching));
    }

    [Theory]
    [InlineData("PInvoke.OpenClipboard(default);", true)]
    [InlineData("Clipboard.SetContent(package);", true)]
    [InlineData("SetClipboardData(1, handle);", true)]
    [InlineData("// the clipboard of the station", false)]
    public void The_rule_sees_a_clipboard_call_and_not_the_word(string line, bool call) =>
        Assert.Equal(call, ClipboardCall().IsMatch(line));

    [GeneratedRegex(@"\b(?:OpenClipboard|SetClipboardData|GetClipboardData|EmptyClipboard|Clipboard\.\w+)\s*\(", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2_000)]
    private static partial Regex ClipboardCall();
}
