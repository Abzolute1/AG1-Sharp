using System.Globalization;

namespace Ag1.Desktop.Presentation.TaskPane;

/// <summary>One active task note, as the Task tab shows it (C23). Its statement is the model's and never trusted.</summary>
/// <param name="Kind">Its kind as the Host sent it, for example <c>decision</c>.</param>
/// <param name="Statement">What it says.</param>
public sealed record NoteLine(string Kind, string Statement)
{
    /// <summary>The kind in words, capitalised: <c>Decision</c>.</summary>
    public string KindWord => Kind.Length == 0 ? string.Empty : Kind[..1].ToUpper(CultureInfo.CurrentCulture) + Kind[1..];

    /// <summary>What a screen reader says for the note.</summary>
    public string AccessibleName => $"{KindWord}: {Statement}";
}
