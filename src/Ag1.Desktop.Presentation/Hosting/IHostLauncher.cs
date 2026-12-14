namespace Ag1.Desktop.Presentation.Hosting;

/// <summary>Starts the Host installed beside the desktop, as <c>ag1s host start</c> does.</summary>
public interface IHostLauncher
{
    /// <summary>Starts the Host; false when its executable is missing or could not be started.</summary>
    bool Start();
}
