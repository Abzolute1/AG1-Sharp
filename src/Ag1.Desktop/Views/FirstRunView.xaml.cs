using Ag1.Contracts.Ipc;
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
    private bool _choosing;
    private bool _watchingModels;
    private ShellContext? _context;

    public FirstRunView()
    {
        InitializeComponent();
        Visibility = Visibility.Collapsed;
    }

    /// <summary>Wires the choices to their Settings pages.</summary>
    internal void Attach(ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        context.Nav.PropertyChanged += (_, _) => Settle();
        context.Shell.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(ShellViewModel.SelectedSession))
            {
                Settle();
            }
        };
        if (context.Start is { } presenter)
        {
            presenter.Start.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName is nameof(ChatStart.IsShown))
                {
                    Settle();
                }
            };
        }

        ProviderChoice.Click += (_, _) => context.Nav.Show(FirstRun.PageOf("providers", "models"));
        ImageChoice.Click += (_, _) => context.Start?.Images();
        LocalChoice.Click += (_, _) => context.Nav.Show(FirstRun.PageOf("local-models", "localmodels", "local", "models"));
    }

    internal async Task RefreshAsync()
    {
        if (_context is not { } context)
        {
            return;
        }

        ShellViewModel shell = context.Shell;
        HostSetupBody? setup = await shell.SetupAsync(CancellationToken.None).ConfigureAwait(true);
        _choosing = FirstRun.Of(setup, shell.Sessions.Count) == FirstRunStep.Choices;
        context.Start?.Use(setup, shell.Sessions.Count);
        Settle();
        if (_choosing && !_watchingModels && shell.ModelsPage is { } models)
        {
            _watchingModels = true;
            models.Profiles.CollectionChanged += (_, _) =>
            {
                if (_choosing)
                {
                    Faults.Run(RefreshAsync);
                }
            };
        }
    }

    private void Settle()
    {
        if (_choosing && _context is { Nav.Page.Length: 0, Shell.SelectedSession: null } context && context.Start?.Start.IsShown != true)
        {
            if (Visibility != Visibility.Visible)
            {
                Show();
            }
        }
        else
        {
            Hide();
        }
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
