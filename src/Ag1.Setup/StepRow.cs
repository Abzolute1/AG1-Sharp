using System.ComponentModel;
using System.Runtime.CompilerServices;
using Ag1.Cli.Setup;

namespace Ag1.Setup;

/// <summary>One step as the window lists it: its name, where it stands, and a short line of what it is doing or did.</summary>
internal sealed class StepRow(SetupStep step, string title) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The step of <see cref="SetupRun"/> this row shows.</summary>
    public SetupStep Step { get; } = step;

    /// <summary>What the step does, in a few words.</summary>
    public string Title { get; } = title;

    /// <summary>Where it stands.</summary>
    public StepState State
    {
        get;
        set => Set(ref field, value);
    }

    /// <summary>What it is doing or did, in a few words; empty when there is nothing to add.</summary>
    public string Detail
    {
        get;
        set => Set(ref field, value);
    } = string.Empty;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
