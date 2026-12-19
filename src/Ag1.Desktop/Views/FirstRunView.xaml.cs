using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views;

/// <summary>
/// The first screen with no model at all (<see cref="FirstRun"/>): its two choices lead into Settings at the page that sets each up. Once
/// the Host has a model, the window decides again and goes straight into a new chat.
/// </summary>
internal sealed partial class FirstRunView : UserControl
{
    public FirstRunView()
    {
        InitializeComponent();
        Visibility = Visibility.Collapsed;
    }

    /// <summary>Wires the choices to their Settings pages.</summary>
    internal void Attach(ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ProviderChoice.Click += (_, _) => context.Nav.Show(FirstRun.PageOf("providers", "models"));
        ImageChoice.Click += (_, _) => context.Start?.Images();
        LocalChoice.Click += (_, _) => context.Nav.Show(FirstRun.PageOf("local-models", "localmodels", "local", "models"));
    }

    /// <summary>Shows the screen, with the keyboard on its first choice.</summary>
    internal void Show()
    {
        Visibility = Visibility.Visible;
        ProviderChoice.Focus(FocusState.Programmatic);
    }

    /// <summary>Hides the screen.</summary>
    internal void Hide() => Visibility = Visibility.Collapsed;
}
