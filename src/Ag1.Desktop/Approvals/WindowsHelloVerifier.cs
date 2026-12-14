using System.Runtime.InteropServices;
using Ag1.Desktop.Presentation.Approvals;
using Windows.Security.Credentials.UI;

namespace Ag1.Desktop.Approvals;

/// <summary>
/// The desktop's Windows Hello (P6.4 contract 6; plan revision 92, design notes C36):
/// <c>UserConsentVerifier</c>, asked for the app's own window through the Windows SDK projection the app already targets,
/// so no package is added. There is no switch that replaces it. A Windows call that fails reads as "cannot be asked": the app
/// never fails for it, and nothing is approved.
/// </summary>
internal sealed class WindowsHelloVerifier(nint window) : IHelloVerifier
{
    /// <inheritdoc />
    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await UserConsentVerifier.CheckAvailabilityAsync().AsTask(cancellationToken).ConfigureAwait(true) == UserConsentVerifierAvailability.Available;
        }
        catch (COMException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<HelloResult> VerifyAsync(string message, CancellationToken cancellationToken)
    {
        if (!await IsAvailableAsync(cancellationToken).ConfigureAwait(true))
        {
            return HelloResult.Unavailable;
        }

        UserConsentVerificationResult result;
        try
        {
            result = await UserConsentVerifierInterop.RequestVerificationForWindowAsync(window, message).AsTask(cancellationToken).ConfigureAwait(true);
        }
        catch (COMException)
        {
            return HelloResult.Unavailable;
        }

        return result switch
        {
            UserConsentVerificationResult.Verified => HelloResult.Verified,
            UserConsentVerificationResult.DeviceNotPresent or UserConsentVerificationResult.NotConfiguredForUser or UserConsentVerificationResult.DisabledByPolicy or UserConsentVerificationResult.DeviceBusy => HelloResult.Unavailable,
            _ => HelloResult.NotVerified,
        };
    }
}
