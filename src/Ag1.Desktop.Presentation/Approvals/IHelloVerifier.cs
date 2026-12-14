namespace Ag1.Desktop.Presentation.Approvals;

/// <summary>
/// Windows Hello as the desktop asks it, for its own window (P6.4 contract 6; plan revision 92, C36). The app has one real
/// verifier and no switch that replaces it; the view model tests give their own.
/// </summary>
public interface IHelloVerifier
{
    /// <summary>Whether Windows Hello is set up and can be asked on this PC.</summary>
    Task<bool> IsAvailableAsync(CancellationToken cancellationToken);

    /// <summary>Asks the person at the PC to confirm with Windows Hello, showing <paramref name="message"/>.</summary>
    Task<HelloResult> VerifyAsync(string message, CancellationToken cancellationToken);
}
