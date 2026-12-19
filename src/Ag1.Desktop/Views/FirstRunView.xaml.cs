using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views;

/// <summary>Setup actions inside the new chat. Choosing an image needs no language model.</summary>
internal sealed partial class FirstRunView : UserControl
{
    private ShellContext? _context;
    private System.Collections.Specialized.INotifyCollectionChanged? _watch;

    public FirstRunView()
    {
        InitializeComponent();
        Visibility = Visibility.Collapsed;
        SizeChanged += (_, args) =>
        {
            bool narrow = args.NewSize.Width < 384;
            Choices.Orientation = narrow ? Orientation.Vertical : Orientation.Horizontal;
            foreach (Button button in Choices.Children.OfType<Button>())
            {
                button.HorizontalAlignment = narrow ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
            }
        };
    }

    internal void Attach(ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        ProviderChoice.Click += (_, _) => context.Nav.Show(FirstRun.PageOf("providers", "models"));
        ImageChoice.Click += (_, _) => context.Start?.Images();
        LocalChoice.Click += (_, _) => context.Nav.Show(FirstRun.PageOf("models.local", "models"));
    }

    internal async Task RefreshAsync()
    {
        if (_context is not { } context)
        {
            return;
        }

        ShellViewModel shell = context.Shell;
        HostSetupBody? setup = await shell.SetupAsync(CancellationToken.None).ConfigureAwait(true);
        context.Start?.Use(setup, shell.Sessions.Count);
        if (shell.ModelsPage?.Profiles is { } profiles && !ReferenceEquals(_watch, profiles))
        {
            if (_watch is not null)
            {
                _watch.CollectionChanged -= Updated;
            }

            _watch = profiles;
            _watch.CollectionChanged += Updated;
        }
    }

    private void Updated(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args)
    {
        if (_context?.Start?.NeedsModel == true)
        {
            Faults.Run(RefreshAsync);
        }
    }
}
