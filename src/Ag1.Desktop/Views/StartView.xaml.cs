using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views;

/// <summary>The main region before a session is open: connecting, no Host, a refused or ended connection, nothing chosen.</summary>
internal sealed partial class StartView : UserControl
{
    public StartView()
    {
        InitializeComponent();
    }

    /// <summary>The window's shared state; null until the window attaches it.</summary>
    internal ShellContext? Context { get; private set; }

    /// <summary>Attaches the window's state and wires the connection's buttons.</summary>
    internal void Attach(ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Context = context;
        StartHostButton.Click += (_, _) => Faults.Run(() => context.Shell.ConnectAsync(startHost: true, CancellationToken.None));
        RetryButton.Click += (_, _) => Faults.Run(() => context.Shell.ConnectAsync(startHost: false, CancellationToken.None));
        ReconnectButton.Click += (_, _) => Faults.Run(() => context.Shell.ConnectAsync(startHost: false, CancellationToken.None));
        StartNewSession.Click += (_, _) => Faults.Run(() => context.Commands.NewSessionAsync(StartNewSession));
        ImagesButton.Click += (_, _) => Faults.Run(() => ImageEditorView.OpenAsync(this, context.Shell));
        Bindings.Update();
    }

}
