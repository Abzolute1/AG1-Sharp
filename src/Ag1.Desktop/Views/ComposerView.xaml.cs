using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace Ag1.Desktop.Views;

/// <summary>
/// The composer (C33; v11's card): Enter sends, Shift+Enter is a new line; send and stop; the access and model pickers; files attached
/// with the plus or dropped on the card, named in a quiet row above the input and sent with the message (2026-12-03). A message sent
/// while the local model is starting waits for it (plan revision 140), and the model menu says why a local model did not start (plan
/// revision 142).
/// </summary>
internal sealed partial class ComposerView : UserControl, IDisposable
{
    private readonly Hosting.LocalModelServer _localServer = new();
    private readonly ComposerAttachments _attachments;
    private readonly ImageComposer _images;
    private readonly Dictionary<string, string> _returnedPictures = new(StringComparer.Ordinal);
    internal ImageComposerSessions? ImageSessions { get; private set; }
    private ComposerControls? _controls;
    private Action? _sent;
    private Presentation.Shell.LocalModelLaunch? _launch;
    private System.Collections.ObjectModel.ObservableCollection<QueuedPrompt>? _queued;

    public ComposerView()
    {
        InitializeComponent();
        SizeChanged += (_, args) => Dock.Padding = args.NewSize.Width < 500
            ? new Microsoft.UI.Xaml.Thickness(12, 8, 12, 8) : new Microsoft.UI.Xaml.Thickness(24, 12, 24, 12);
        Card.SizeChanged += (_, args) => LayoutActions(args.NewSize.Width);
        _attachments = new ComposerAttachments(this, AttachedFiles, AttachedProblem, AttachedStrip);
        _images = new ImageComposer(Composer, ImagePanel, Card);
    }

    // Keep send, steer, queue and stop reachable together when the task or preview pane takes the remaining room.
    private void LayoutActions(double width)
    {
        bool narrow = width < 488;
        Toolbar.RowSpacing = narrow ? 4 : 0;
        Grid.SetRow(ModelPicker, narrow ? 1 : 0);
        Grid.SetColumn(ModelPicker, narrow ? 0 : 2);
        Grid.SetColumnSpan(ModelPicker, narrow ? 3 : 1);
        Grid.SetRow(SendActions, narrow ? 1 : 0);
        Grid.SetRow(ContextAmount, 0);
        Grid.SetColumnSpan(ContextAmount, narrow ? 2 : 1);
        ModelPicker.HorizontalAlignment = narrow ? Microsoft.UI.Xaml.HorizontalAlignment.Left : Microsoft.UI.Xaml.HorizontalAlignment.Right;
        AccessPicker.MaxWidth = Math.Clamp(width - 164, 60, 156);
    }

    /// <summary>The window's shared state; null until the window attaches it.</summary>
    internal ShellContext? Context { get; private set; }

    /// <summary>Attaches the window's state; <paramref name="sent"/> runs once a message has left the composer.</summary>
    internal void Attach(ShellContext context, Action sent)
    {
        ArgumentNullException.ThrowIfNull(context);
        Context = context;
        GoalTracker.Attach(context);
        _sent = sent;
        _controls = new ComposerControls(context.Shell, new ComposerParts(AccessPicker, AccessLabel, ModelPicker, ModelLabel, ModelEffort, Card, Composer), context.Nav.Show);
        _ = new Ag1.Desktop.PlanStrip(context.Shell, PlanBar, ReviewButton, SendBackButton, Composer);
        _ = new FolderLine(context, FolderSlot, Composer, _attachments.AttachPathsAsync);
        _controls.ModelOpened = () => Faults.Run(EnsureLocalModelAsync);
        _controls.ModelChanged = _attachments.ShowBlind;
        ImageSessions = new ImageComposerSessions(context, _images, _attachments, sent);
        _controls.IncludeImages(_images, context.Preferences, ImageSessions.Open);
        Composer.Paste += _attachments.OnComposerPaste;
        PastedTexts.Shared ??= new PastedTexts(ComposerImages.PastedFolder, TimeProvider.System);
#if DEBUG
        PasteProbe.Start(this, SingleInstance.DataDirectory());
#endif
        _launch = new Presentation.Shell.LocalModelLaunch(_localServer.Starter, TimeProvider.System);
        _launch.PropertyChanged += (_, _) => ShowLaunch();
        CancelLoadButton.Click += (_, _) => _launch.CancelWait();
        OpenLogButton.Click += (_, _) => Faults.Run(OpenLogAsync);
        SendButton.Click += (_, _) => Send();
        QueueButton.Click += (_, _) => Send(queue: true);
        AttachButton.Click += (_, _) =>
        {
            if (_images.Editor is { } editor)
            {
                editor.Open();
            }
            else
            {
                Faults.Run(_attachments.AttachAsync);
            }
        };
        context.Shell.PropertyChanged += OnShellChanged;
        FollowDraft();
        FollowQueue();
        _attachments.FollowAttachments();
        Card.AllowDrop = true;
        Card.DragOver += (_, args) => _attachments.Accept(args);
        Card.Drop += (_, args) => Faults.Run(() => _attachments.DroppedAsync(args.DataView));
        StopButton.Click += (_, _) => Stop();
        Composer.PreviewKeyDown += OnComposerKey;
        Bindings.Update();
    }

    /// <summary>
    /// Starts the model on this PC when the selected session's model is that one and its server does not answer (plan revision 139;
    /// 2026-12-03): at launch, when the model menu opens, when it is chosen, and before a message is sent. The chip and the line above
    /// the card say what is happening; the Host's answer is what counts as ready. True once the model can answer.
    /// </summary>
    public Task<bool> EnsureLocalModelAsync()
    {
        if (_images.Editor is not null || Context?.Shell is not { ModelsPage: { } models } shell || _controls is not { } controls || _launch is not { } launch)
        {
            return Task.FromResult(true);
        }

        // The session's own model, as the menu read it; before its first read, the model new sessions take.
        Presentation.Shell.ModelChoice? model = controls.ModelRead
            ? controls.CurrentModel
            : models.Profiles.FirstOrDefault(static card => card.InUse) is { } card ? Presentation.Shell.ModelChoice.Of(card.Profile, inUse: true) : null;
        Domain.Ids.SessionId? session = controls.ModelRead && shell.SelectedSession is { IsClosed: false } open ? Domain.Ids.SessionId.Parse(open.SessionId) : null;
        return launch.EnsureAsync(model, Path.Combine(SingleInstance.DataDirectory(), "desktop"), token => AnswersAsync(models, session, token), CancellationToken.None);
    }

    private void OnShellChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (string.Equals(args.PropertyName, nameof(Presentation.Shell.ShellViewModel.Conversation), StringComparison.Ordinal))
        {
            FollowDraft();
            FollowQueue();
            _attachments.FollowAttachments();
        }
    }

    private void FollowDraft()
    {
        if (Context?.Shell is { } shell)
        {
            ImageSessions?.Leaving();
            string text = shell.Drafts.SwitchTo(shell.Conversation?.SessionId, Composer.Text);
            Composer.Text = text;
            Composer.SelectionStart = text.Length;
            ImageSessions?.Arrived();
            if (shell.Conversation is { } active && _returnedPictures.Remove(active.SessionId, out string? picture))
            {
                RestorePicture(active, picture);
            }
        }
    }

    private static void RestorePicture(ConversationViewModel chat, string path)
    {
        var picture = new AttachedFile(Path.GetFileName(path), path, path) { IsImage = true };
        chat.Attachments.Restore([picture], picked: null);
    }

    internal void ReturnDraft(string sessionId, string typed, string? picture = null)
    {
        if (picture is not null)
        {
            if (Context?.Shell.Conversation is { } chat && string.Equals(sessionId, chat.SessionId, StringComparison.Ordinal))
            {
                RestorePicture(chat, picture);
            }
            else
            {
                _returnedPictures[sessionId] = picture;
            }
        }

        if (Context?.Shell.Drafts.ReturnTo(sessionId, typed, Composer.Text) is { } restored)
        {
            Composer.Text = restored;
            Composer.SelectionStart = restored.Length;
        }
    }

    public void Dispose()
    {
        if (Context is { } context)
        {
            context.Shell.PropertyChanged -= OnShellChanged;
        }

        if (_queued is { } queue)
        {
            queue.CollectionChanged -= OnQueued;
        }

        Composer.Paste -= _attachments.OnComposerPaste;
        Composer.PreviewKeyDown -= OnComposerKey;
        ImageSessions?.Shutdown();
        _attachments.Dispose();
        _launch?.CancelWait();
        _localServer.Dispose();
    }

    /// <summary>The pickers' labels, for the palette's "Switch model…" and "Switch access level…".</summary>
    internal (string Model, string Access) PickerLabels => (_controls?.ModelLabel ?? string.Empty, _controls?.AccessLabel ?? string.Empty);

    /// <summary>Opens the model menu from its button.</summary>
    internal void OpenModelMenu() => _controls?.OpenModel();

    /// <summary>Opens the access menu from its button.</summary>
    internal void OpenAccessMenu() => _controls?.OpenAccess();

    /// <summary>Whether the server of the model on this PC answers: the Host has read the model it serves.</summary>
    private static async Task<bool> AnswersAsync(Presentation.Pages.ModelsViewModel models, Domain.Ids.SessionId? session, CancellationToken cancellationToken)
    {
        try
        {
            Contracts.Ipc.ModelListBody listed = await models.ReadAsync(session, cancellationToken).ConfigureAwait(true);
            return listed.Profiles.Any(profile => profile.Local && profile.Served is not null && string.Equals(profile.Id, listed.InUse, StringComparison.Ordinal));
        }
        catch (Exception refused) when (refused is Contracts.Ipc.HostCallException or IOException or ObjectDisposedException)
        {
            return false;
        }
    }

    /// <summary>The chip, its spinner and the line above the card, as the start of the model on this PC stands.</summary>
    private void ShowLaunch()
    {
        if (_launch is not { } launch || _controls is not { } controls)
        {
            return;
        }

        controls.ModelStatus = launch.Status;
        controls.ModelProblem = launch.Problem;
        ModelStarting.Visibility = launch.IsStarting ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
        CancelLoadButton.Visibility = ModelStarting.Visibility;
        ToolTipService.SetToolTip(ModelPicker, launch.Problem ?? (controls.CurrentModel is { } current ? current.Name + " · " + current.Detail : null));
        string line = launch.Detail ?? launch.Problem ?? string.Empty;
        LocalNoteText.Text = line;
        LocalNote.Visibility = line.Length > 0 ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
        OpenLogButton.Visibility = launch is { Problem: not null, LogPath: not null } ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
    }

    /// <summary>"Open its log": the server's own output, in the app Windows opens text files with.</summary>
    private async Task OpenLogAsync()
    {
        if (_launch?.LogPath is { } log)
        {
            await Windows.System.Launcher.LaunchFileAsync(await Windows.Storage.StorageFile.GetFileFromPathAsync(log));
        }
    }

    /// <summary>Sends what the composer holds as a turn of the selected session, and empties the composer.</summary>
    private void Send(bool queue = false)
    {
        if (_images.Editor is { } images)
        {
            images.Send();
            return;
        }

        // A long paste is the message's words too (row D-P8-120): it may go with no words typed.
        if (Context?.Shell.Conversation is not { } conversation || _controls is not { } controls
            || (string.IsNullOrWhiteSpace(Composer.Text) && conversation.Attachments.PastedItems.Count == 0))
        {
            return;
        }

        // A chat whose model is gone, or that never had one, opens as any other: the menu opens to ask for one, and the words stay.
        if (controls.ModelRead && controls.CurrentModel is null)
        {
            controls.OpenModel();
            return;
        }

        bool plan = controls.PlanArmed;
        if (plan && conversation.Attachments.HasFiles)
        {
            // A plan's goal takes no files; they stay attached, and so do the words.
            conversation.Attachments.Refuse("A plan takes no attached files yet. Remove them, or turn Plan off to send them with a message.");
            return;
        }

        // A goal is refused as a plan is (row D-P8-87): its files and words stay, and the sentence says what to do.
        Presentation.Goals.GoalChoice choice = controls.GoalChoice;
        Presentation.Goals.GoalRequest? goal = controls.GoalArmed ? new(choice.CriteriaList, choice.Budgets) : null;
        if (goal is not null && (conversation.Attachments.HasFiles || choice.Problem is not null))
        {
            conversation.Attachments.Refuse(choice.Problem is { } problem
                ? problem + " Change it in Goal options."
                : "A goal takes no attached files yet. Remove them, or turn Goal off to send them with a message.");
            return;
        }

        // Images wait for a model that can see them; the sentence above the input says so, and nothing is lost.
        _attachments.ShowBlind();
        if (!conversation.Attachments.CanSend)
        {
            return;
        }

        // The long pastes go inside the message, after the typed words, as the owner's own words: in a chat, a plan and a goal alike.
        string typed = Composer.Text;
        IReadOnlyList<AttachedFile> pasted = [.. conversation.Attachments.Items];
        AttachedFile? picked = conversation.Attachments.Picked;
        string prompt = conversation.Attachments.MessageWith(typed);
        Composer.Text = string.Empty;
        IReadOnlyList<string>? files = conversation.Attachments.Take();
        _sent?.Invoke();
        Faults.Run(() => SendWhenReadyAsync(conversation, (prompt, typed, pasted), plan, files, goal, picked, queue));
        controls.Sent();
    }

    /// <summary>
    /// Sends once the model can answer: a message to the model on this PC waits while its server is started and loaded (plan revision
    /// 140), its bubble in the chat from the first moment (<see cref="ComposerSend"/>, 2026-12-13). One that cannot start, or that the
    /// Host did not take, keeps the message: its words and attachments return to its own draft ahead of newer text,
    /// and the line above the card, or the chat's, says why.
    /// </summary>
    internal async Task SendWhenReadyAsync(ConversationViewModel conversation, (string Prompt, string Typed, IReadOnlyList<AttachedFile> Pasted) message, bool plan, IReadOnlyList<string>? files, Presentation.Goals.GoalRequest? goal, AttachedFile? picked = null, bool queue = false)
    {
        if (!await ComposerSend.SendAsync(conversation, message.Prompt, EnsureLocalModelAsync, plan, files, goal, queue,
            images: message.Pasted is [] or [{ IsImage: true }] && string.Equals(message.Prompt, message.Typed, StringComparison.Ordinal)
                ? Context?.Preferences.Images.ChatTool() : null, imageAttached: message.Pasted is [{ IsImage: true }]).ConfigureAwait(true))
        {
            ReturnDraft(conversation.SessionId, message.Typed);
            conversation.Attachments.Restore(message.Pasted, picked);
        }
    }

    /// <summary>The controls under the message box: the model, and whether Plan or Goal is armed for the next message.</summary>
    internal ComposerControls? Controls => _controls;

    internal void PasteText(string text, bool plain) => _attachments.PasteText(text, plain);

    internal void PutInline(AttachedFile file) => _attachments.PutInline(file);

    private void OnThumbnailLoaded(object sender, Microsoft.UI.Xaml.RoutedEventArgs args) => _attachments.OnThumbnailLoaded(sender, args);

    private void OnPastedOpen(object sender, Microsoft.UI.Xaml.RoutedEventArgs args) => _attachments.OnPastedOpen(sender, args);

    private void OnPastedKey(object sender, KeyRoutedEventArgs args) => _attachments.OnPastedKey(sender, args);

    private void OnPastedMenu(Microsoft.UI.Xaml.UIElement sender, ContextRequestedEventArgs args) => _attachments.OnPastedMenu(sender, args);

    private void OnUnattach(object sender, Microsoft.UI.Xaml.RoutedEventArgs args) => _attachments.OnUnattach(sender, args);

    /// <summary>Shows the queue strip while follow-ups wait, for the session open now.</summary>
    private void FollowQueue()
    {
        if (_queued is { } old)
        {
            old.CollectionChanged -= OnQueued;
        }

        _queued = Context?.Shell.Conversation?.Queue.Items;
        if (_queued is { } items)
        {
            items.CollectionChanged += OnQueued;
        }

        OnQueued(this, null!);
    }

    private void OnQueued(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args) =>
        QueueStrip.Visibility = _queued is { Count: > 0 } ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;

    /// <summary>A queued follow-up's ×: it is taken back before it is sent.</summary>
    private void OnUnqueue(object sender, Microsoft.UI.Xaml.RoutedEventArgs _)
    {
        if (sender is Microsoft.UI.Xaml.FrameworkElement { Tag: QueuedPrompt item })
        {
            Context?.Shell.Conversation?.RemoveQueued(item);
        }
    }

    private void OnRetryQueued(object sender, Microsoft.UI.Xaml.RoutedEventArgs _)
    {
        if (sender is Microsoft.UI.Xaml.FrameworkElement { Tag: QueuedPrompt item })
        {
            Context?.Shell.Conversation?.RetryQueued(item);
        }
    }

    /// <summary>Stops the current send, or a turn already running when this view opened.</summary>
    private void Stop()
    {
        if (_images.Editor is { Busy: true } image)
        {
            image.Cancel();
        }
        else if (Context?.Shell.Conversation is { IsRunning: true } conversation)
        {
            Faults.Run(conversation.StopAsync);
        }
    }

    /// <summary>
    /// Enter sends or steers. Ctrl+Enter queues a separate turn. Shift+Enter inserts a new line.
    /// Esc stops a running turn when nothing else is open. Ctrl+Shift+V pastes words into the input however long they are (row D-P8-120).
    /// </summary>
    private void OnComposerKey(object _, KeyRoutedEventArgs args)
    {
        bool shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);
        if (_images.HandleEscape(args))
        {
            return;
        }

        if (args.Key == VirtualKey.Enter && !shift)
        {
            args.Handled = true;
            Send(queue: InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down));
        }
        else if (args.Key == VirtualKey.V && shift && InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down))
        {
            args.Handled = true;
            Faults.Run(_attachments.PastePlainAsync);
        }
        else if (args.Key == VirtualKey.Escape && _launch is { IsStarting: true } loading)
        {
            args.Handled = true;
            loading.CancelWait();
        }
        else if (args.Key == VirtualKey.Escape && Context?.Shell.Conversation is { IsRunning: true })
        {
            args.Handled = true;
            Stop();
        }
    }
}
