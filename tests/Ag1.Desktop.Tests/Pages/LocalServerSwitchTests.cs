using System.ComponentModel;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// Models → Local models' "Keep the model server running when AG1 closes" (2026-12-13): off at first, its two quiet lines, kept in the
/// desktop's own preferences at once; whose server runs, in words, "started outside AG1" among them; and "Stop the server" only for one
/// AG1 started, never reaching another.
/// </summary>
public sealed class LocalServerSwitchTests : IDisposable
{
    private readonly string _data = Directory.CreateTempSubdirectory("ag1s-keep-switch-").FullName;

    private string File => DisplayPreferences.FileIn(_data);

    [Fact]
    public void The_switch_is_off_at_first_says_its_line_and_is_kept_at_once_in_the_desktops_preferences()
    {
        DisplayPreferences preferences = DisplayPreferences.Load(File);
        var model = new LocalServerSwitch(preferences, static () => LocalServerState.None, static () => false);
        var changed = new List<string?>();
        model.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        Assert.False(model.Keep);
        Assert.Equal("Keep the model server running when AG1 closes", LocalServerSwitch.Name);
        Assert.Equal("The server AG1 started stops when you close AG1, and its GPU memory is freed.", model.Line);

        model.Keep = true;

        Assert.Equal("The server keeps running after you close AG1, so the next start is instant. It keeps its GPU memory until you stop it.", model.Line);
        Assert.Equal([nameof(LocalServerSwitch.Keep), nameof(LocalServerSwitch.Line)], changed);
        Assert.True(preferences.KeepServer);
        Assert.True(DisplayPreferences.Load(File).KeepServer);

        model.Keep = false;
        Assert.False(DisplayPreferences.Load(File).KeepServer);
    }

    [Fact]
    public void A_server_change_of_the_preference_is_raised_for_whoever_follows_it()
    {
        DisplayPreferences preferences = DisplayPreferences.InMemory();
        var raised = new List<string?>();
        ((INotifyPropertyChanged)preferences).PropertyChanged += (_, args) => raised.Add(args.PropertyName);

        new LocalServerSwitch(preferences, static () => LocalServerState.None, static () => false).Keep = true;

        Assert.Contains(raised, static name => string.Equals(name, nameof(DisplayPreferences.KeepServer), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(LocalServerState.Started, "A server AG1 started is running.", true)]
    [InlineData(LocalServerState.Outside, "The server running now was started outside AG1. AG1 never stops it.", false)]
    [InlineData(LocalServerState.None, "No server AG1 started is running.", false)]
    public void The_state_is_said_in_words_and_Stop_is_offered_only_for_a_server_AG1_started(LocalServerState state, string words, bool canStop)
    {
        int stops = 0;
        var model = new LocalServerSwitch(DisplayPreferences.InMemory(), () => state, () => ++stops > 0);

        Assert.Equal((words, canStop), (model.StateWords, model.CanStop));
        model.Stop();
        Assert.Equal(canStop ? 1 : 0, stops);
    }

    [Fact]
    public void Stop_the_server_stops_AG1s_says_so_and_looks_again()
    {
        LocalServerState state = LocalServerState.Started;
        var model = new LocalServerSwitch(DisplayPreferences.InMemory(), () => state, () =>
        {
            state = LocalServerState.None;
            return true;
        });

        model.Stop();

        Assert.Equal(("The server AG1 started was stopped. Its GPU memory is free.", LocalServerState.None, false), (model.Note, model.State, model.CanStop));
        Assert.Equal("Stop the server", LocalServerSwitch.StopName);
    }

    [Fact]
    public void The_state_is_looked_at_again_when_asked()
    {
        LocalServerState state = LocalServerState.None;
        var model = new LocalServerSwitch(DisplayPreferences.InMemory(), () => state, static () => false);
        state = LocalServerState.Outside;

        model.Refresh();

        Assert.Equal(LocalServerSwitch.OutsideWords, model.StateWords);
        Assert.Contains("started outside AG1", model.StateWords, StringComparison.Ordinal);
    }

    public void Dispose() => Directory.Delete(_data, recursive: true);
}
