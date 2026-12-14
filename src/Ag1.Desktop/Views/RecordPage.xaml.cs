using Ag1.Desktop.Presentation.TaskPane;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views;

/// <summary>
/// The session record (C33): contract 3's views in a page of the main region, made the first time it is opened. History's
/// rows open their event in Advanced, read again from the Host (C26).
/// </summary>
internal sealed partial class RecordPage : UserControl
{
    private SessionRecord? _record;

    public RecordPage()
    {
        InitializeComponent();
    }

    /// <summary>The window's shared state; null until the window attaches it.</summary>
    internal ShellContext? Context { get; private set; }

    /// <summary>Attaches the window's state and wires the record's controls.</summary>
    internal void Attach(ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Context = context;
        _record = new SessionRecord(
            new RecordParts(DetailsTabs, [("task", TaskTab), ("context", ContextTab), ("history", HistoryTab), ("evidence", EvidenceTab), ("episodes", EpisodesTab), ("plans", PlansTab), ("advanced", AdvancedTab)], LaterTab, RecordBack),
            context.Nav.Show,
            () => Faults.Run(() => context.Shell.TaskPane?.Journal.LoadAsync(CancellationToken.None) ?? Task.CompletedTask));
        HistoryList.ItemClick += (_, args) => Inspect(args.ClickedItem as HistoryRow);
        HistoryList.ContainerContentChanging += (_, args) => Describe(args);
        CopyPayload.Click += (_, _) => Rendering.CopyButton.Copy(context.Shell.TaskPane?.Inspector.Payload ?? string.Empty, CopyPayload, "Copy the payload");
        Bindings.Update();
    }

    /// <summary>Opens the record on <paramref name="view"/>.</summary>
    internal void Open(string view) => _record?.Open(view);

    /// <summary>History's rows (C26), each of which opens its event in Advanced, carry their id and name for UI Automation.</summary>
    private static void Describe(ContainerContentChangingEventArgs args)
    {
        if (args.Item is HistoryRow row)
        {
            AutomationProperties.SetAutomationId(args.ItemContainer, row.Id);
            AutomationProperties.SetName(args.ItemContainer, row.AccessibleName);
        }
    }

    /// <summary>Opens an event of History in the Advanced tab, read again from the Host (C26).</summary>
    private void Inspect(HistoryRow? row)
    {
        if (row is not null && Context?.Shell.TaskPane is { } pane)
        {
            Faults.Run(() => pane.Inspector.ShowAsync(row.Seq, CancellationToken.None));
            _record?.Open("advanced");
        }
    }

    /// <summary>Reads a plan's text from the Host for the Plans tab (C26); the button's tag is the plan's id.</summary>
    private void OnReadPlan(object sender, RoutedEventArgs _)
    {
        if (sender is FrameworkElement { Tag: string plan } && Context?.Shell.TaskPane is { } pane)
        {
            Faults.Run(() => pane.Plan.ShowAsync(plan, CancellationToken.None));
        }
    }
}
