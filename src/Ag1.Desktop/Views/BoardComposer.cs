using Ag1.Desktop.Presentation.Preview;

namespace Ag1.Desktop.Views;

/// <summary>
/// What the owner does on a board, for the message box of the session that shows it, only while that session is the one open: a file pointed
/// at on a folder's board is named in the message (plan revision 184, row D-P8-107); on the session's board of mockups (2026-12-10) a
/// mockup's sendPrompt, which the board passes on only for the owner's own click or key in that mockup, fills the box and never sends; an
/// Approve is sent at once when the chat can take a message and neither Plan nor Goal is armed, and otherwise waits in the box; a point or
/// an Ask for changes makes the message about that mockup's version, an Ask puts the owner in the box, and a Save asks where to keep it.
/// </summary>
internal sealed class BoardComposer
{
    private readonly ComposerView _view;
    private long _picks;

    /// <summary>What a mockup's sendPrompt last put in the message box, while the box still holds just that; null otherwise.</summary>
    private string? _prompted;

    private BoardComposer(ComposerView view) => _view = view;

    /// <summary>Follows what <paramref name="desk"/>'s boards say, for <paramref name="view"/>; a Save's dialog opens over <paramref name="window"/>.</summary>
    public static void Follow(PreviewDesk desk, ComposerView view, Func<nint> window)
    {
        ArgumentNullException.ThrowIfNull(desk);
        var composer = new BoardComposer(view);
        desk.Picked += (_, picked) => composer.Pick(picked.Path, picked.SessionId);
        desk.Mockup.Said += (_, said) =>
        {
            if (said is { Kind: MockupSaidKind.Keep, Reference: { } kept })
            {
                Faults.Run(() => Preview.MockupKeeper.KeepAsync(desk.Mockup, kept, window()));
            }
            else
            {
                composer.FromMockup(said);
            }
        };
    }

    /// <summary>
    /// Names the file the owner pointed at on the mockup board of <paramref name="sessionId"/> in that session's message, in the place of the
    /// one pointed at before, or takes it off for null; the latest pick wins when two are read at once.
    /// </summary>
    private void Pick(string? relative, string sessionId)
    {
        if (_view.Context?.Shell is not { Conversation: { } conversation, SelectedSession: { WorkspacePath: { Length: > 0 } folder } session }
            || !string.Equals(session.SessionId, sessionId, StringComparison.Ordinal))
        {
            return;
        }

        long turn = ++_picks;
        if (relative is null)
        {
            conversation.Attachments.Pick(null, folder, session.IsChat);
            return;
        }

        string path = Path.GetFullPath(Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar)));
        Faults.Run(async () =>
        {
            IReadOnlyList<(string Path, long Bytes, bool IsText, bool IsImage)> files = await AttachFiles.ReadAsync([path]).ConfigureAwait(true);
            if (turn == _picks && files.Count == 1)
            {
                conversation.Attachments.Pick(files[0], folder, session.IsChat);
            }
        });
    }

    /// <summary>What the session's board of mockups said for the message box.</summary>
    private void FromMockup(MockupSaidEventArgs said)
    {
        if (_view.Context?.Shell is not { Conversation: { } conversation, SelectedSession: { } session } || !string.Equals(session.SessionId, said.SessionId, StringComparison.Ordinal))
        {
            return;
        }

        switch (said.Kind)
        {
            case MockupSaidKind.Prompt when said.Text is { } text:
                string composed = MockupWords.Composed(_view.Composer.Text, _prompted, text);
                _view.Composer.Text = composed;
                _prompted = string.Equals(composed, text, StringComparison.Ordinal) ? text : null;
                Typed();
                break;
            case MockupSaidKind.Approve when said.Text is { } approval:
                // At once only as Enter would send its words alone; with Plan or Goal armed, or the chat busy, they wait in the box.
                if (_view.Controls is { } controls && MockupWords.ApprovalSentAtOnce(
                    conversation.IsRunning || conversation.IsSending, !(controls.ModelRead && controls.CurrentModel is null), controls.PlanArmed, controls.GoalArmed))
                {
                    Faults.Run(() => _view.SendWhenReadyAsync(conversation, (approval, approval, []), plan: false, files: null, goal: null));
                }
                else
                {
                    _view.Composer.Text = MockupWords.Composed(_view.Composer.Text, _prompted, approval);
                    _prompted = null;
                    Typed();
                }

                break;
            case MockupSaidKind.Ask:
                conversation.Attachments.Refer(said.Reference);
                Typed();
                break;
            case MockupSaidKind.Point:
                conversation.Attachments.Refer(said.Reference);
                break;
            default:
                break;
        }
    }

    /// <summary>The caret at the end of the message box, which takes the keyboard.</summary>
    private void Typed()
    {
        _view.Composer.SelectionStart = _view.Composer.Text.Length;
        _ = _view.Composer.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
    }
}
