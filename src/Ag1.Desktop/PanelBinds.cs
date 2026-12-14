using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Presentation.TaskPane;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop;

/// <summary>
/// What the session panel's markup binds through (Session-v11): the context swatches, the workers' counter; and the todo marks, which the
/// live to-do list over the message box draws since it left the panel (2026-12-10).
/// </summary>
internal static class PanelBinds
{
    /// <summary>A context kind's swatch fill.</summary>
    internal static Brush Swatch(string swatch) => Brush(swatch switch
    {
        ContextKind.Messages => "Ag1ContextMessagesBrush",
        ContextKind.Results => "Ag1ContextResultsBrush",
        ContextKind.Tools => "Ag1ContextToolsBrush",
        ContextKind.Reserved => "Ag1StrongBorderBrush",
        ContextKind.Free => "Ag1MutedBrush",
        _ => "Ag1SubtleForegroundBrush",
    });

    /// <summary>A swatch's edge: the free space alone is outlined.</summary>
    internal static Brush SwatchEdge(string swatch) => Brush(string.Equals(swatch, ContextKind.Free, StringComparison.Ordinal) ? "Ag1StrongBorderBrush" : "Ag1TransparentBrush");

    /// <summary>A todo's ink: settled items in the quiet grey, the one in hand and those to come in the reading colour.</summary>
    internal static Brush TodoInk(string status) => Brush(status is "done" or "cancelled" ? "Ag1SubtleForegroundBrush" : "Ag1ForegroundBrush");

    /// <summary>The tick of a done item.</summary>
    internal static Visibility TodoDone(string status) => string.Equals(status, "done", StringComparison.Ordinal) ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The filled square of the item in hand.</summary>
    internal static Visibility TodoDoing(string status) => string.Equals(status, "inProgress", StringComparison.Ordinal) ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>A fold of the to-do list: a chevron pointing down while it shows what it holds, to the right while it does not.</summary>
    internal static string FoldGlyph(bool open) => open ? "\uE70D" : "\uE76C";

    /// <summary>The Workers heading's counter: "1 of 4 agents working" when the Host says, else how many run.</summary>
    internal static string WorkersLine(SessionItem? session, string running) =>
        session?.Facts.AgentsLine is { Length: > 0 } agents ? agents : running;

    /// <summary>A background task's command is in the code font; a worker's words are not.</summary>
    internal static FontFamily LabelFont(string kind) =>
        (FontFamily)Application.Current.Resources[string.Equals(kind, Presentation.TaskPane.WorkRow.Task, StringComparison.Ordinal) ? "Ag1CodeFont" : "Ag1InterfaceFont"];

    /// <summary>What a screen reader says of the branch row.</summary>
    internal static string BranchName(string branch) => branch.Length == 0 || string.Equals(branch, SessionLabels.NoBranch, StringComparison.Ordinal) ? branch : "Branch " + branch;

    /// <summary>What a screen reader says of the working-memory row.</summary>
    internal static string MemoryName(string mode) => "Working memory: " + mode + ". Choose how much stays in view.";

    private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];
}
