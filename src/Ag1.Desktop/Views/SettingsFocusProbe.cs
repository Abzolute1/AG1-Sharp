#if DEBUG
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop.Views;

/// <summary>
/// A debug build's hand on Settings' list for the focus UI test: honoured only in an unseen window (<see cref="UnseenWindow"/>) with
/// <c>AG1S_DESKTOP_FOCUS_PROBE=1</c>. A test writes <c>focus-probe/&lt;name&gt;.&lt;how&gt;</c> holding a row's automation id; the probe
/// chooses that row as a person would, <c>pointer</c> (the row takes the focus as a click gives it, then is pressed) or <c>keyboard</c>
/// (as Tab gives it, then Enter), or <c>none</c> (pressed without the focus, as UI Automation's Invoke does), and once the page is shown
/// writes <c>&lt;name&gt;.focus</c>: the automation id of what holds the focus, its focus state, and whether it is in the list.
/// </summary>
internal sealed class SettingsFocusProbe
{
    /// <summary>The variable a test sets, to <c>1</c>.</summary>
    public const string Variable = "AG1S_DESKTOP_FOCUS_PROBE";

    private static readonly List<SettingsFocusProbe> Kept = [];

    private readonly SettingsPage _page;
    private readonly Panel _list;
    private readonly string _folder;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _timer;
    private (string Name, int Ticks)? _waiting;

    private SettingsFocusProbe(SettingsPage page, Panel list, string folder)
    {
        _page = page;
        _list = list;
        _folder = folder;
    }

    /// <summary>Starts the probe when the test asked for it in an unseen window.</summary>
    public static void Start(SettingsPage page, Panel list, string dataDirectory)
    {
        bool unseen = UnseenWindow.Requested(Environment.GetEnvironmentVariable(Ag1.Contracts.Ipc.HostEnvironment.DataDirectoryVariable), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        if (!unseen || !string.Equals(Environment.GetEnvironmentVariable(Variable), "1", StringComparison.Ordinal))
        {
            return;
        }

        var probe = new SettingsFocusProbe(page, list, Path.Combine(dataDirectory, "focus-probe"));
        Directory.CreateDirectory(probe._folder);
        probe._timer = page.DispatcherQueue.CreateTimer();
        probe._timer.Interval = TimeSpan.FromMilliseconds(50);
        probe._timer.Tick += (_, _) => probe.Poll();
        probe._timer.Start();
        Kept.Add(probe);
    }

    private void Poll()
    {
        if (_waiting is { } waiting)
        {
            // A few ticks for the page to be shown and the list made anew, then where the focus is.
            if (waiting.Ticks < 10)
            {
                _waiting = (waiting.Name, waiting.Ticks + 1);
                return;
            }

            _waiting = null;
            File.WriteAllText(Path.Combine(_folder, waiting.Name + ".focus"), Where());
            return;
        }

        string? call = Directory.EnumerateFiles(_folder).Where(static path => Path.GetExtension(path) is ".pointer" or ".keyboard" or ".none").Order(StringComparer.Ordinal).FirstOrDefault();
        if (call is null)
        {
            return;
        }

        string row = File.ReadAllText(call).Trim();
        File.Delete(call);
        string how = Path.GetExtension(call)[1..];
        if (Rows(_list).FirstOrDefault(button => string.Equals(AutomationProperties.GetAutomationId(button), row, StringComparison.Ordinal)) is { } chosen)
        {
            if (!string.Equals(how, "none", StringComparison.Ordinal))
            {
                _ = chosen.Focus(string.Equals(how, "pointer", StringComparison.Ordinal) ? FocusState.Pointer : FocusState.Keyboard);
            }

            ((IInvokeProvider)new ButtonAutomationPeer(chosen)).Invoke();
        }

        _waiting = (Path.GetFileNameWithoutExtension(call), 0);
    }

    private string Where()
    {
        object? focused = _page.XamlRoot is { } root ? FocusManager.GetFocusedElement(root) : null;
        if (focused is not DependencyObject element)
        {
            return "nothing";
        }

        string id = AutomationProperties.GetAutomationId(element);
        string state = element is Control control ? control.FocusState.ToString() : "?";
        bool inList = false;
        for (DependencyObject? at = element; at is not null; at = VisualTreeHelper.GetParent(at))
        {
            inList |= ReferenceEquals(at, _list);
        }

        return string.Create(CultureInfo.InvariantCulture, $"{id}\n{state}\n{(inList ? "list" : "page")}\n{element.GetType().Name}");
    }

    private static IEnumerable<Button> Rows(Panel panel)
    {
        foreach (UIElement child in panel.Children)
        {
            if (child is Button button)
            {
                yield return button;
            }
            else if (child is Panel inner)
            {
                foreach (Button row in Rows(inner))
                {
                    yield return row;
                }
            }
        }
    }
}
#endif
