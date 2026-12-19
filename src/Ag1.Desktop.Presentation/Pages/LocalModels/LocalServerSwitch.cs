using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// "Keep the model server running when AG1 closes" on Models → Local models (the owner's request of 2026-12-13), with whose server runs
/// and "Stop chat server" for one AG1 started. The switch is the desktop's own preference (<see cref="DisplayPreferences.KeepServer"/>),
/// saved at once and followed at once by a server already running; a server AG1 did not start is never stopped, in either position.
/// </summary>
public sealed class LocalServerSwitch : ObservableObject
{
    /// <summary>The switch's name.</summary>
    public const string Name = "Keep the model server running when AG1 closes";

    /// <summary>The line under the switch when it is off.</summary>
    public const string OffLine = "Closing AG1 stops its chat server and frees memory.";

    /// <summary>The line under the switch when it is on.</summary>
    public const string OnLine = "The chat model stays in memory for a faster start next time.";

    /// <summary>The state when a server AG1 started runs.</summary>
    public const string StartedWords = "AG1’s chat server is running.";

    /// <summary>The state when a server runs that AG1 did not start.</summary>
    public const string OutsideWords = "This chat server was started outside AG1. Closing AG1 leaves it running.";

    /// <summary>The state when no server AG1 started runs.</summary>
    public const string NoneWords = "AG1’s chat server is off.";

    /// <summary>The action that stops the server AG1 started.</summary>
    public const string StopName = "Stop chat server";

    private readonly DisplayPreferences _preferences;
    private readonly Func<LocalServerState> _state;
    private readonly Func<bool> _stop;
    private LocalServerState _shown;
    private string _note = string.Empty;

    /// <summary>The switch over <paramref name="preferences"/>, asking <paramref name="state"/> whose server runs and stopping AG1's with <paramref name="stop"/>.</summary>
    public LocalServerSwitch(DisplayPreferences preferences, Func<LocalServerState> state, Func<bool> stop)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(stop);
        (_preferences, _state, _stop) = (preferences, state, stop);
        _shown = state();
    }

    /// <summary>Whether the server AG1 started keeps running when AG1 closes; saved at once.</summary>
    public bool Keep
    {
        get => _preferences.KeepServer;
        set
        {
            if (_preferences.KeepServer == value)
            {
                return;
            }

            _preferences.KeepServer = value;
            OnPropertyChanged(nameof(Keep));
            OnPropertyChanged(nameof(Line));
        }
    }

    /// <summary>The quiet line under the switch, as it stands.</summary>
    public string Line => Keep ? OnLine : OffLine;

    /// <summary>Whose server runs, as last looked at.</summary>
    public LocalServerState State
    {
        get => _shown;
        private set
        {
            if (SetProperty(ref _shown, value))
            {
                OnPropertyChanged(nameof(StateWords));
                OnPropertyChanged(nameof(CanStop));
            }
        }
    }

    /// <summary>The state in words.</summary>
    public string StateWords => State switch
    {
        LocalServerState.Started => StartedWords,
        LocalServerState.Outside => OutsideWords,
        _ => NoneWords,
    };

    /// <summary>Whether "Stop the server" is offered: a server AG1 started runs.</summary>
    public bool CanStop => State == LocalServerState.Started;

    /// <summary>What the last stop did; empty before one.</summary>
    public string Note
    {
        get => _note;
        private set => SetProperty(ref _note, value);
    }

    /// <summary>Looks again at whose server runs.</summary>
    public void Refresh() => State = _state();

    /// <summary>Stops the server AG1 started, and only that one; says what it did.</summary>
    public void Stop()
    {
        if (!CanStop)
        {
            Refresh();
            return;
        }

        Note = _stop() ? "AG1 stopped its chat server." : "The chat server had already stopped.";
        Refresh();
    }
}
