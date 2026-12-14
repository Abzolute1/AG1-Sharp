using Ag1.Domain.Preview;

namespace Ag1.Domain.Ports;

/// <summary>
/// The preview of one session as its Kernel reaches it (design spec P9.0, plan revision 167): the pane of the desktop app that shows
/// the session's page, the same page the user sees. A session has this port only when a desktop app showed previews when it was loaded;
/// the call fails plainly when none does any longer.
/// </summary>
public interface IPreview
{
    /// <summary>Runs <paramref name="order"/> in the pane and returns what it saw.</summary>
    /// <exception cref="Errors.ToolException">
    /// <see cref="Errors.ErrorCodes.PreviewUnavailable"/> with no desktop app to ask, <see cref="Errors.ErrorCodes.PreviewRefused"/> for a
    /// target the preview does not open, <see cref="Errors.ErrorCodes.PreviewFailed"/> when the page or the read did not finish.
    /// </exception>
    Task<PreviewAnswer> RunAsync(PreviewOrder order, CancellationToken cancellationToken);

    /// <summary>
    /// Stores <paramref name="order"/> as the next version of its mockup, outside the workspace, and shows it on the session's mockup board
    /// (the <c>mockup</c> tool, 2026-12-10); the answer's text says what was shown, whether it loaded, and its script errors.
    /// </summary>
    /// <exception cref="Errors.ToolException">
    /// <see cref="Errors.ErrorCodes.PreviewRefused"/> for a mockup beyond the session's bounds, which says what to do instead.
    /// </exception>
    Task<MockupShown> ShowMockupAsync(MockupOrder order, CancellationToken cancellationToken);
}
