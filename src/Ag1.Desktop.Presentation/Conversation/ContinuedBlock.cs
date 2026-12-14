using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// The first block of a turn the harness started itself to carry a goal on (plan revision 171, row D-P8-93), in place of the user's
/// message: the turn's start says so, never its words. One quiet line, "Goal continued, turn 3", closed until the reader opens it to
/// read what the harness told the model, so that every message shown as the owner's is one the owner wrote.
/// </summary>
public sealed partial class ContinuedBlock : TranscriptBlock
{
    internal ContinuedBlock(string turnId)
        : base(turnId, "continued")
    {
    }

    /// <inheritdoc />
    public override bool StartsTurn => true;

    /// <summary>What the harness told the model, whole, shown when the line is open.</summary>
    [ObservableProperty]
    public partial string Text { get; private set; } = string.Empty;

    /// <summary>Which of the goal's turns it is.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Line), nameof(AutomationName))]
    public partial int GoalTurn { get; private set; }

    /// <summary>Whether the reader opened it to read the harness's words.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutomationName))]
    public partial bool IsExpanded { get; private set; }

    /// <summary>Whether the Host sent the harness's words cut short.</summary>
    [ObservableProperty]
    public partial bool IsCut { get; private set; }

    /// <summary>The line: "Goal continued, turn 3".</summary>
    public string Line => string.Create(CultureInfo.CurrentCulture, $"Goal continued, turn {GoalTurn}");

    /// <summary>What a screen reader says for the line, and what choosing it does.</summary>
    public string AutomationName => Line + (IsExpanded ? ". Hide what the harness told the model" : ". Show what the harness told the model");

    /// <summary>The automation id of the line.</summary>
    public string AutomationId => $"conversation.continued.{TurnId}";

    /// <summary>Opens or closes the harness's words.</summary>
    public void Toggle() => IsExpanded = !IsExpanded;

    internal void Show(string text, bool cut, int goalTurn)
    {
        Text = text;
        IsCut = cut;
        GoalTurn = goalTurn;
    }
}
