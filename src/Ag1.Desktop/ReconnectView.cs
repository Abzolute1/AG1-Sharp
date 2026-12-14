using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop;

/// <summary>
/// What the window keeps while the Host is away (audit D16): the conversation's scroll position. The shell keeps the list, the
/// selection and the session panel by itself; when it opens the selected session again on the new connection, its conversation is
/// read anew, and the reader is put back where they were reading once it has been drawn.
/// </summary>
internal static class ReconnectView
{
    /// <summary>
    /// Keeps <paramref name="scroll"/>'s place across a reconnection of <paramref name="shell"/>: a reader who followed the end follows it
    /// still, and one who moved the view while the Host was away is left where they went (the scroll fix of 2026-12-04).
    /// </summary>
    public static void Keep(ShellViewModel shell, ScrollViewer scroll, FollowRule follow)
    {
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(scroll);
        ArgumentNullException.ThrowIfNull(follow);
        double? kept = null;
        int moment = 0;
        shell.PropertyChanged += (_, args) =>
        {
            if (string.Equals(args.PropertyName, nameof(ShellViewModel.State), StringComparison.Ordinal) && shell.State == ConnectionState.Reconnecting)
            {
                kept = follow.IsFollowing ? null : scroll.VerticalOffset;
                moment = follow.Reader.Count;
            }
        };
        shell.Reopened += (_, _) =>
        {
            if (kept is not { } offset || follow.Reader.Since(moment))
            {
                kept = null;
                return;
            }

            kept = null;

            // Once the conversation read again has been laid out, and only if the reader has still not moved: at once, as a restore is never animated.
            _ = scroll.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (!follow.Reader.Since(moment))
                {
                    follow.Restore(offset);
                }
            });
        };
    }
}
