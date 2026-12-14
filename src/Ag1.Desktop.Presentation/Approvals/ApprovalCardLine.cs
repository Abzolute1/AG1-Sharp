namespace Ag1.Desktop.Presentation.Approvals;

/// <summary>One quiet label and value line under Details.</summary>
/// <param name="Label">What it is, in the Host's or the app's words.</param>
/// <param name="Value">Its value, escaped as the request's values are.</param>
/// <param name="Id">Its automation id.</param>
public sealed record ApprovalCardLine(string Label, string Value, string Id)
{
    /// <summary>What a screen reader says for it.</summary>
    public string AccessibleName => Label + ": " + Value;
}
