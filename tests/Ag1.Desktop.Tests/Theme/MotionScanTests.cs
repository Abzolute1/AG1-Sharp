using Ag1.Testing;

namespace Ag1.Desktop.Tests.Theme;

/// <summary>
/// AC-6.12's motion (plan revision 99, design notes C43): the app starts an animation in one place, <c>Motion</c>
/// with its surface moves in <c>MotionMoves</c> (split 2026-12-03 for the 400-line limit), which start none when Windows' "Animation
/// effects" is off. No other code of the app starts a storyboard or a composition
/// animation, and its XAML declares none and no transition.
/// </summary>
public sealed class MotionScanTests
{
    private static readonly string[] CodeWords = ["Storyboard", "StartAnimation", "BeginAnimation", "ThemeTransition", "ImplicitAnimations", "KeyFrameAnimation"];
    private static readonly string[] XamlWords = ["<Storyboard", "Transitions>", "ThemeTransition", "ThemeAnimation", "VisualTransition"];

    [Fact]
    public void Only_Motion_starts_an_animation_and_the_xaml_declares_none()
    {
        string app = RepositoryPaths.Source("Ag1.Desktop");
        string[] found =
        [
            .. Sources(app, "*.cs").Where(static path => Path.GetFileName(path) is not ("Motion.cs" or "MotionMoves.cs"))
                .SelectMany(path => CodeWords.Where(word => File.ReadAllText(path).Contains(word, StringComparison.Ordinal)).Select(word => Path.GetRelativePath(app, path) + ": " + word)),
            .. Sources(app, "*.xaml")
                .SelectMany(path => XamlWords.Where(word => File.ReadAllText(path).Contains(word, StringComparison.Ordinal)).Select(word => Path.GetRelativePath(app, path) + ": " + word)),
        ];

        Assert.Empty(found);
        Assert.Contains("if (!Enabled)", File.ReadAllText(Path.Combine(app, "Motion.cs")), StringComparison.Ordinal);
        string moves = File.ReadAllText(Path.Combine(app, "MotionMoves.cs"));
        Assert.Contains("if (!Motion.Enabled)", moves, StringComparison.Ordinal);
    }

    private static IEnumerable<string> Sources(string root, string pattern) =>
        Directory.GetFiles(root, pattern, SearchOption.AllDirectories)
            .Where(static path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
}
