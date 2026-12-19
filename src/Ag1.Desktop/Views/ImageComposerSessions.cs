using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;

namespace Ag1.Desktop.Views;

/// <summary>Each chat has its own image draft, including the in-flight request. A chat switch never moves pixels or consent.</summary>
internal sealed class ImageComposerSessions
{
    private readonly Dictionary<string, ImageEditorView> _drafts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _imageMode = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _returnedPictures = new(StringComparer.Ordinal);
    private ImageReader? _reader;
    private readonly ShellContext _context;
    private readonly ComposerAttachments _attachments;
    private readonly Action _sent;
    private string? _id;
    private readonly ImageComposer _slot;

    public ImageComposerSessions(ShellContext context, ImageComposer slot, ComposerAttachments attachments, Action sent)
    {
        (_context, _slot, _attachments, _sent) = (context, slot, attachments, sent);
        _slot.Chat = StartAsync;
        _slot.Attach = AttachAsync;
    }

    internal bool Editing => _slot.Editor is not null;

    public void Open(bool cloud)
    {
        if (_context.Shell.Conversation is { } chat && _context.Shell.SelectedSession is { IsClosed: false } && string.Equals(_id, chat.SessionId, StringComparison.Ordinal))
        {
            var editor = _slot.Begin(_context.Shell, _context.Preferences, cloud);
            if (chat.Attachments.Items is [{ IsImage: true } file] && !editor.Busy)
            {
                Faults.Run(async () =>
                {
                    bool loaded = await editor.LoadPathAsync(file.FullPath).ConfigureAwait(true);
                    if (loaded && ReferenceEquals(chat, _context.Shell.Conversation) && ReferenceEquals(editor, _slot.Editor)
                        && chat.Attachments.Items.Contains(file))
                    {
                        chat.Attachments.Remove(file);
                    }
                });
            }
        }
    }

    private void Edit(ShownImage picture)
    {
        if (!ReferenceEquals(_reader, picture.Reader) || !ReferenceEquals(_reader, _context.Shell.Conversation?.ChatImages)
            || _context.Shell.SelectedSession is not { IsClosed: false })
        {
            return;
        }

        if (_context.Shell.Conversation?.Attachments is { HasFiles: true } files)
        {
            files.Refuse("You already have an attachment. Remove it before choosing a different picture to edit.");
            return;
        }

        Open(_slot.Editor?.Cloud ?? (_context.Preferences.Images.Cloud && !_context.Preferences.Images.LocalChat));
        _slot.Editor?.Edit(picture);
    }

    private void Detach()
    {
        if (_reader is not null)
        {
            _reader.Edit = null;
            _reader = null;
        }
    }

    public void Leaving()
    {
        Detach();
        if (_id is { } id && _slot.Editor is { } editor)
        {
            _drafts[id] = editor;
        }

        _slot.Hide();
        _id = null;
    }

    public void ReturnPhoto(string sessionId, string path)
    {
        if (_context.Shell.Conversation is { } chat && string.Equals(sessionId, chat.SessionId, StringComparison.Ordinal))
        {
            var picture = new AttachedFile(Path.GetFileName(path), path, path) { IsImage = true };
            chat.Attachments.Restore([picture], picked: null);
        }
        else
        {
            _returnedPictures[sessionId] = path;
        }
    }

    public void Arrived()
    {
        _id = _context.Shell.Conversation?.SessionId;
        if (_context.Shell.SelectedSession is { IsClosed: false } && _context.Shell.Conversation?.ChatImages is { } reader)
        {
            _reader = reader;
            reader.Edit = Edit;
        }

        if (_id is { } id && _drafts.Remove(id, out ImageEditorView? previous) && _context.Shell.SelectedSession is { IsClosed: false })
        {
            _slot.Show(previous);
        }
        else if (_id is { } reopened && _imageMode.Remove(reopened, out bool cloud))
        {
            Open(cloud);
        }

        if (_id is { } session && _returnedPictures.Remove(session, out string? returned))
        {
            ReturnPhoto(session, returned);
        }

        // Retire only inactive previews. A returning image prompt must never go to the text model.
        foreach (string key in _drafts.Where(static p => !p.Value.Keep).Take(Math.Max(0, _drafts.Count - 3)).Select(static p => p.Key).ToList())
        {
            _imageMode[key] = _drafts[key].Cloud;
            _drafts.Remove(key);
        }
    }

    public bool TakeFrom(ImageComposer start, ConversationViewModel conversation)
    {
        if (!ReferenceEquals(conversation, _context.Shell.Conversation) || !string.Equals(_id, conversation.SessionId, StringComparison.Ordinal)
            || start.Editor is not { } editor || _slot.Editor is not null || _slot.Input.Text.Length > 0
            || conversation.Attachments.HasFiles || conversation.IsRunning)
        {
            return false;
        }

        string draft = start.Input.Text;
        start.Hide();
        start.Input.Text = string.Empty;
        _slot.Input.Text = draft;
        _slot.Show(editor);
        _sent();
        return true;
    }

    public void Shutdown()
    {
        Detach();
        _imageMode.Clear();
        _returnedPictures.Clear();
        _slot.Editor?.Cancel();
        foreach (ImageEditorView editor in _drafts.Values)
        {
            editor.Cancel();
        }

        _drafts.Clear();
    }

    private Task<ConversationViewModel?> StartAsync(ImageEditorView editor, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ConversationViewModel? chat = _context.Shell.Conversation;
        if (chat is null || !ReferenceEquals(editor, _slot.Editor) || !string.Equals(_id, chat.SessionId, StringComparison.Ordinal) || _context.Shell.SelectedSession is not { IsClosed: false })
        {
            return Task.FromResult<ConversationViewModel?>(null);
        }

        if (chat.Attachments.HasFiles)
        {
            throw new InvalidOperationException("Choose one picture to edit. Remove other attachments before sending.");
        }

        _sent();
        return Task.FromResult<ConversationViewModel?>(chat);
    }

    private async Task<bool> AttachAsync(ImageCanvasBody image, CancellationToken token)
    {
        if (_context.Shell.Conversation is not { } origin || !string.Equals(_id, origin.SessionId, StringComparison.Ordinal))
        {
            return false;
        }

        string path = await ComposerImages.StageAsync(image.Png, TimeProvider.System, token).ConfigureAwait(true);
        token.ThrowIfCancellationRequested();
        if (!ReferenceEquals(origin, _context.Shell.Conversation) || origin.Attachments.HasFiles)
        {
            return false;
        }

        await _attachments.AttachPathsAsync([path]).ConfigureAwait(true);
        return origin.Attachments.Items.Any(item => string.Equals(item.FullPath, path, StringComparison.OrdinalIgnoreCase));
    }
}
