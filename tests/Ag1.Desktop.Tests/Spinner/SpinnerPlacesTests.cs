using System.Text.RegularExpressions;
using Ag1.Testing;

namespace Ag1.Desktop.Tests.Spinner;

/// <summary>
/// Where the app shows a model at work, it shows the tesseract spinner (the owner's "the tesseract will be our spinner", 2026-12-03),
/// and the broken ring it replaced is gone. The spinner's code takes its colours from the theme's brushes, writes no colour of its own,
/// listens to the frame in one place only, asks whether motion is allowed, and stops listening when nothing may move. Read from the
/// desktop's sources, since the control itself needs a window.
/// </summary>
public sealed class SpinnerPlacesTests
{
    [Theory]
    [InlineData("Views/Transcript/StatusView.cs", "Ui.Spinner()")]
    [InlineData("Views/Transcript/ThinkingView.cs", "Ui.Spinner()")]
    [InlineData("Views/Transcript/WorkRowView.cs", "Ui.Spinner()")]
    [InlineData("Views/Sidebar.xaml", "<spin:TesseractSpinner")]
    [InlineData("Views/SessionPanelView.xaml", "<spin:TesseractSpinner")]
    [InlineData("Views/ComposerView.xaml", "<spin:TesseractSpinner x:Name=\"ModelStarting\"")]
    public void A_model_at_work_is_shown_with_the_tesseract(string file, string use)
    {
        Assert.Contains(use, Read(file), StringComparison.Ordinal);
    }

    [Fact]
    public void A_group_of_steps_shows_no_spinner_since_what_runs_is_said_once_by_the_live_line()
    {
        // D-P8-65 (the owner, 2026-12-04): the one live line at the end of the turn carries the tesseract; a group's line only says what is done.
        Assert.DoesNotContain("Ui.Spinner()", Read("Views/Transcript/WorkView.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void The_broken_ring_is_gone_from_the_app()
    {
        string app = RepositoryPaths.Source("Ag1.Desktop");
        string[] found =
        [
            .. Sources(app).Where(path => Regex.IsMatch(File.ReadAllText(path), @"StrokeDashArray\s*=\s*(""2,1\.5""|\[2, 1\.5\])|Ui\.Ring\(|Motion\.Spin\(", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, TimeSpan.FromSeconds(1)))
                .Select(path => Path.GetRelativePath(app, path)),
        ];

        Assert.Empty(found);
    }

    [Fact]
    public void The_spinner_draws_in_the_themes_colours_listens_to_the_frame_in_one_place_and_respects_reduced_motion()
    {
        string control = Read("Spinner/TesseractSpinner.cs");
        string clock = Read("Spinner/SpinnerClock.cs");
        foreach (string code in (string[])[control, clock])
        {
            Assert.DoesNotMatch(new Regex("#[0-9a-fA-F]{6}|Colors\\.|FromArgb\\(0x|FromArgb\\(\\d", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)), code);
        }

        Assert.Contains("Resources[\"Ag1ForegroundBrush\"]", clock, StringComparison.Ordinal);
        Assert.Contains("Resources[\"Ag1SubtleForegroundBrush\"]", clock, StringComparison.Ordinal);
        Assert.Contains("Motion.Enabled", clock, StringComparison.Ordinal);
        Assert.Contains("CompositionTarget.Rendering += OnFrame", clock, StringComparison.Ordinal);
        Assert.Contains("CompositionTarget.Rendering -= OnFrame", clock, StringComparison.Ordinal);
        Assert.DoesNotContain("CompositionTarget.Rendering", control, StringComparison.Ordinal);

        // A spinner hidden by an ancestor waits for layout, not for frames, and one out of view or in a hidden window stops.
        Assert.Contains("LayoutUpdated += OnLayout", control, StringComparison.Ordinal);
        Assert.Contains("EffectiveViewportChanged += OnViewport", control, StringComparison.Ordinal);
        Assert.Contains("OverlappedPresenterState.Minimized", control, StringComparison.Ordinal);
        Assert.Contains("IsHostVisible", control, StringComparison.Ordinal);
    }

    private static string Read(string file) => File.ReadAllText(Path.Combine(RepositoryPaths.Source("Ag1.Desktop"), file.Replace('/', Path.DirectorySeparatorChar)));

    private static IEnumerable<string> Sources(string root) =>
        Directory.GetFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(static path => path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".xaml", StringComparison.Ordinal))
            .Where(static path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
}
