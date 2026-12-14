using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop.Views;

/// <summary>
/// The journal's banner (audit J1, J4): shown while <c>host.status</c> says the Host cannot save. "How to repair" opens and closes
/// the repair's command and words; Copy puts the command on the clipboard and says so for a moment.
/// </summary>
internal sealed partial class JournalBannerView : UserControl
{
    public JournalBannerView()
    {
        InitializeComponent();
    }

    /// <summary>The window's shared state; null until the window attaches it.</summary>
    internal ShellContext? Context { get; private set; }

    /// <summary>Attaches the window's state and wires the banner's buttons.</summary>
    internal void Attach(ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Context = context;
        RepairToggle.Click += (_, _) => ShowRepair(Repair.Visibility != Visibility.Visible);
        CopyCommand.Click += (_, _) =>
        {
            if (context.Shell.Journal?.Command is { } command && Faults.Copy(command))
            {
                CopyCommand.Content = "Copied";
                AutomationProperties.SetName(CopyCommand, "Copied the repair command");
            }
        };
        context.Shell.PropertyChanged += (_, args) =>
        {
            if (string.Equals(args.PropertyName, nameof(Presentation.Shell.ShellViewModel.Journal), StringComparison.Ordinal) && context.Shell.Journal is null)
            {
                ShowRepair(false);
            }
        };
        Bindings.Update();
    }

    /// <summary>Opens or closes the repair; its button says which for a screen reader.</summary>
    private void ShowRepair(bool open)
    {
        Repair.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        RepairChevron.RenderTransform = new RotateTransform { Angle = open ? 180 : 0 };
        CopyCommand.Content = "Copy";
        AutomationProperties.SetName(CopyCommand, "Copy the repair command");
        AutomationProperties.SetName(RepairToggle, open ? "Hide how to repair" : "How to repair");
    }
}
