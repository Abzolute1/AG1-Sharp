namespace Ag1.Desktop.Presentation.Approvals;

/// <summary>One field of a request as the dialog shows it (C28): its label and its value escaped.</summary>
/// <param name="Index">Its place in the request, from 0.</param>
/// <param name="Label">What it is; the Host's words, never the model's.</param>
/// <param name="Text">Its value as <see cref="ApprovalText.Shown"/> gives it.</param>
/// <param name="Detail">Whether it is what the Host fixed, shown under Details (C41).</param>
public sealed record ApprovalFieldItem(int Index, string Label, string Text, bool Detail = false)
{
    /// <summary>The longest value drawn on one line beside its label (C41).</summary>
    public const int ShortLength = 72;

    /// <summary>Whether the value fits on one line beside its label; a longer one is drawn as a block of code.</summary>
    public bool IsShort => Text.Length <= ShortLength && !Text.Contains('\n', StringComparison.Ordinal);

    /// <summary>The automation id of its value.</summary>
    public string Id => "approval.field." + Index.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>What a screen reader says for it.</summary>
    public string AccessibleName => Label + ": " + Text;
}
