using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop.Rendering;

/// <summary>
/// What is left of the code-built Markdown view (v11 stage B replaced it with <c>Views/Transcript</c>): the shared brush lookup
/// the approval dialog still calls, which another stage owns and this one does not touch.
/// </summary>
internal static class MarkdownView
{
    internal static Brush Brush(string key) => (Brush)Application.Current.Resources[key];
}
