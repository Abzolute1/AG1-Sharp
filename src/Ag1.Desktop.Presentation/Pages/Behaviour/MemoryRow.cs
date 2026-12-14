using System.Globalization;
using Ag1.Contracts.Ipc;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// One model on Models → Working memory: its name and where it runs, its working memory as the Host holds it (Auto, Lean, Balanced,
/// Roomy, or a fixed ceiling), its one line: the Host's own sentence of how the model's working memory stands and why
/// (<c>context.mode.read</c>'s <c>Reason</c>, 2026-12-03), else the line on that choice's trade; and the Advanced field for an exact
/// ceiling in tokens.
/// </summary>
public sealed partial class MemoryRow : ObservableObject
{
    public MemoryRow(string id, string name, string line)
    {
        Id = id;
        Name = name;
        Line = line;
    }

    /// <summary>The model's profile id, which <c>context.mode.set</c> takes.</summary>
    public string Id { get; }

    /// <summary>The model's name.</summary>
    public string Name { get; }

    /// <summary>Where it runs: "Anthropic · in the cloud".</summary>
    public string Line { get; }

    /// <summary>The mode in force, as the wire spells it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Trade), nameof(ChoiceIndex), nameof(IsFixed), nameof(AccessibleName))]
    public partial string Mode { get; private set; } = MemoryWords.Auto;

    /// <summary>The fixed ceiling in tokens; null unless the mode is fixed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Trade), nameof(AccessibleName))]
    public partial int? Ceiling { get; private set; }

    /// <summary>What the Advanced field holds: the fixed ceiling as typed or as the Host holds it; empty when none is set.</summary>
    [ObservableProperty]
    public partial string CeilingText { get; set; } = string.Empty;

    /// <summary>Whether the Advanced field is open.</summary>
    [ObservableProperty]
    public partial bool IsAdvancedOpen { get; set; }

    /// <summary>Whether a change is on its way.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>The Host's sentence of how the model's working memory stands and why; null when it gave none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Trade))]
    public partial string? Reason { get; private set; }

    /// <summary>The row's one line: the Host's reason when it gave one, else the line on the trade of the mode in force.</summary>
    public string Trade => Reason is { Length: > 0 } reason ? reason : MemoryWords.Trade(Mode, Ceiling);

    /// <summary>Where the mode stands in <see cref="MemoryWords.Choices"/>; -1 for a fixed ceiling, which none of them is.</summary>
    public int ChoiceIndex
    {
        get
        {
            for (int index = 0; index < MemoryWords.Choices.Count; index++)
            {
                if (string.Equals(MemoryWords.Choices[index].Key, Mode, StringComparison.Ordinal))
                {
                    return index;
                }
            }

            return -1;
        }
    }

    /// <summary>Whether a fixed ceiling is in force.</summary>
    public bool IsFixed => string.Equals(Mode, MemoryWords.Fixed, StringComparison.Ordinal);

    /// <summary>The automation id of its row.</summary>
    public string AutomationId => "memory.model." + Id;

    /// <summary>What a screen reader says of its row.</summary>
    public string AccessibleName => Name + ", working memory " + (IsFixed && Ceiling is { } tokens ? "fixed at " + MemoryWords.Tokens(tokens) : (ChoiceIndex >= 0 ? MemoryWords.Choices[ChoiceIndex].Label : Mode));

    /// <summary>Takes the Host's sentence of why from a read of the mode shown; a read of another mode leaves it to that mode's own event.</summary>
    public void TakeReason(ContextModeBody body)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (string.Equals(body.Mode, Mode, StringComparison.Ordinal) && (!IsFixed || body.Ceiling == Ceiling))
        {
            Reason = body.Reason;
        }
    }

    /// <summary>Takes what the Host holds now.</summary>
    public void Take(ContextModeBody body)
    {
        ArgumentNullException.ThrowIfNull(body);
        Reason = body.Reason;
        Mode = body.Mode;
        Ceiling = IsFixed ? body.Ceiling : null;
        CeilingText = Ceiling is { } tokens ? tokens.ToString("N0", CultureInfo.InvariantCulture) : string.Empty;
        if (IsFixed)
        {
            IsAdvancedOpen = true;
        }
    }
}
