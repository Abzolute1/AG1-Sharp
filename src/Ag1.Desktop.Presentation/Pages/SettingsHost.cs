using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The Host-backed pages of Settings for one connection: each page's view model is made the first time its page is shown, on this
/// connection's requests, and is handed every event the Host pushes (a download's progress, usage, a working-memory change). A new
/// connection makes a new one. With <see cref="UseSamples"/> set at start (a debug build's gallery), every page reads the scripted Host
/// of <see cref="SampleSettings"/> instead.
/// </summary>
public sealed class SettingsHost
{
    private readonly Dictionary<Type, SettingsPageModel> _pages = [];
    private readonly IUiDispatcher _ui;

    public SettingsHost(ISettingsCalls calls, IUiDispatcher ui)
    {
        ArgumentNullException.ThrowIfNull(calls);
        ArgumentNullException.ThrowIfNull(ui);
        Calls = calls;
        _ui = ui;
    }

    /// <summary>Whether every page reads the scripted Host: set once at start, from a debug flag.</summary>
    public static bool UseSamples { get; set; }

    /// <summary>The requests of this connection.</summary>
    public ISettingsCalls Calls { get; }

    /// <summary>The pages of <paramref name="connection"/>, or of the scripted Host when <see cref="UseSamples"/> is set.</summary>
    public static SettingsHost Of(HostConnection connection, IUiDispatcher ui) =>
        new(UseSamples ? SampleSettings.Build() : new HostSettingsCalls(connection), ui);

    /// <summary>The page <typeparamref name="T"/>, made by <paramref name="make"/> the first time.</summary>
    public T Page<T>(Func<ISettingsCalls, IUiDispatcher, T> make)
        where T : SettingsPageModel
    {
        ArgumentNullException.ThrowIfNull(make);
        lock (_pages)
        {
            if (!_pages.TryGetValue(typeof(T), out SettingsPageModel? page))
            {
                page = make(Calls, _ui);
                _pages[typeof(T)] = page;
            }

            return (T)page;
        }
    }

    /// <summary>Hands an event of the Host to every page made, on the connection's thread; each posts what it changes to the UI.</summary>
    public void OnEvent(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        SettingsPageModel[] pages;
        lock (_pages)
        {
            pages = [.. _pages.Values];
        }

        foreach (SettingsPageModel page in pages)
        {
            page.OnEvent(envelope);
        }
    }
}
