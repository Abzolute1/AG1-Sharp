namespace Ag1.Desktop.Presentation.Shell;

/// <summary>The verified process started by this window. Disposing it releases the child and the installation locks.</summary>
public interface IImageServerProcess : IDisposable
{
    /// <summary>The selected ephemeral loopback port.</summary>
    int Port { get; }

    /// <summary>Whether this very process still owns its local listener.</summary>
    bool Listening { get; }
}
