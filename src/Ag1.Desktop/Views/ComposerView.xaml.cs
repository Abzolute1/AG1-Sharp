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
    private ComposerControls? _controls;
    private Action? _sent;
    private Presentation.Shell.LocalModelLaunch? _launch;
    private System.Collections.ObjectModel.ObservableCollection<QueuedPrompt>? _queued;
    private Attachments? _attached;

    public ComposerView()
    {
        InitializeComponent();
    }

    /// <summary>The window's shared state; null until the window attaches it.</summary>
    internal ShellContext? Context { get; private set; }

    /// <summary>Attaches the window's state; <paramref name="sent"/> runs once a message has left the composer.</summary>
    internal void Attach(ShellContext context, Action sent)
    {
        ArgumentNullException.ThrowIfNull(context);
        Context = context;
        _sent = sent;
        _controls = new ComposerControls(context.Shell, new ComposerParts(AccessPicker, AccessLabel, ModelPicker, ModelLabel, ModelEffort, Card, Composer), context.Nav.Show);
        _ = new Ag1.Desktop.PlanStrip(context.Shell, PlanBar, ReviewButton, SendBackButton, Composer);
        _ = new FolderLine(context, FolderSlot, Composer, AttachPathsAsync);
        _controls.ModelOpened = () => Faults.Run(EnsureLocalModelAsync);
        _controls.ModelChanged = ShowBlind;
        Composer.Paste += OnComposerPaste;
        PastedTexts.Shared ??= new PastedTexts(ComposerImages.PastedFolder, TimeProvider.System);
#if DEBUG
        PasteProbe.Start(this, SingleInstance.DataDirectory());
#endif
        _launch = new Presentation.Shell.LocalModelLaunch(_localServer.Starter, TimeProvider.System);
        _launch.PropertyChanged += (_, _) => ShowLaunch();
        OpenLogButton.Click += (_, _) => Faults.Run(OpenLogAsync);
        SendButton.Click += (_, _) => Send();
        AttachButton.Click += (_, _) => Faults.Run(AttachAsync);
        context.Shell.PropertyChanged += (_, args) =>
        {
            if (string.Equals(args.PropertyName, nameof(Presentation.Shell.ShellViewModel.Conversation), StringComparison.Ordinal))
            {
                FollowQueue();
                FollowAttachments();
            }
        };
        FollowQueue();
        FollowAttachments();
        Card.AllowDrop = true;
        Card.DragOver += (_, args) => Accept(args);
        Card.Drop += (_, args) => Faults.Run(() => DroppedAsync(args.DataView));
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
        if (Context?.Shell is not { ModelsPage: { } models } shell || _controls is not { } controls || _launch is not { } launch)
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

    public void Dispose() => _localServer.Dispose();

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
        ToolTipService.SetToolTip(ModelPicker, launch.Problem);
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
    private void Send()
    {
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
        ShowBlind();
        if (!conversation.Attachments.CanSend)
        {
            return;
        }

        // The long pastes go inside the message, after the typed words, as the owner's own words: in a chat, a plan and a goal alike.
        string typed = Composer.Text;
        IReadOnlyList<AttachedFile> pasted = conversation.Attachments.PastedItems;
        string prompt = conversation.Attachments.MessageWith(typed);
        Composer.Text = string.Empty;
        IReadOnlyList<string>? files = conversation.Attachments.Take();
        _sent?.Invoke();
        Faults.Run(() => SendWhenReadyAsync(conversation, (prompt, typed, pasted), plan, files, goal));
        controls.Sent();
    }

    /// <summary>
    /// Sends once the model can answer: a message to the model on this PC waits while its server is started and loaded (plan revision
    /// 140), its bubble in the chat from the first moment (<see cref="ComposerSend"/>, 2026-12-13). One that cannot start, or that the
    /// Host did not take, keeps the message: its typed words go back into an empty composer and its long pastes back on the attached row,
    /// and the line above the card, or the chat's, says why.
    /// </summary>
    internal async Task SendWhenReadyAsync(ConversationViewModel conversation, (string Prompt, string Typed, IReadOnlyList<AttachedFile> Pasted) message, bool plan, IReadOnlyList<string>? files, Presentation.Goals.GoalRequest? goal)
    {
        if (!await ComposerSend.SendAsync(conversation, message.Prompt, EnsureLocalModelAsync, plan, files, goal).ConfigureAwait(true)
            && Composer.Text.Length == 0 && ReferenceEquals(Context?.Shell.Conversation, conversation))
        {
            Composer.Text = message.Typed;
            Composer.SelectionStart = message.Typed.Length;
            conversation.Attachments.Restore(message.Pasted);
        }
    }

    /// <summary>Shows the attached files of the session open now, and why one was not attached.</summary>
    private void FollowAttachments()
    {
        if (_attached is { } old)
        {
            old.PropertyChanged -= OnAttachedChanged;
            old.Items.CollectionChanged -= OnAttachedItems;
        }

        _attached = Context?.Shell.Conversation?.Attachments;
        AttachedFiles.ItemsSource = _attached?.Items;
        if (_attached is { } attached)
        {
            attached.PropertyChanged += OnAttachedChanged;
            attached.Items.CollectionChanged += OnAttachedItems;
        }

        ShowBlind();
        ShowAttached();
    }

    /// <summary>Tells the attached files whether the model chosen now cannot see images, as the Host states it (images of 2026-12-04).</summary>
    private void ShowBlind()
    {
        if (_attached is { } attached)
        {
            attached.Blind = _controls is { ModelRead: true, CurrentModel: { Vision: false } model } ? model.Name : null;
        }
    }

    /// <summary>An attached image's thumbnail is made once its box is placed.</summary>
    private void OnThumbnailLoaded(object sender, Microsoft.UI.Xaml.RoutedEventArgs _)
    {
        if (sender is Image { Tag: AttachedFile { IsImage: true } file, Source: null } image)
        {
            Faults.Run(() => ComposerImages.ThumbnailAsync(image, file));
        }
    }

    /// <summary>
    /// Ctrl+V with files copied, or a picture with no words beside it, attaches them to the message (images of 2026-12-04); words paste
    /// into the input, the text box's own paste with its own undo, unless they are longer than <see cref="PastedText.MostLines"/> lines or
    /// <see cref="PastedText.MostChars"/> characters: those become a document on the message (row D-P8-120, <see cref="PasteText"/>).
    /// </summary>
    private void OnComposerPaste(object _, TextControlPasteEventArgs args)
    {
        Windows.ApplicationModel.DataTransfer.DataPackageView data = Windows.ApplicationModel.DataTransfer.Clipboard.GetContent();
        if (ComposerImages.Attaches(data))
        {
            args.Handled = true;
            Faults.Run(async () => await AttachPathsAsync(await ComposerImages.PathsAsync(data, TimeProvider.System).ConfigureAwait(true)).ConfigureAwait(true));
            return;
        }

        if (!data.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text))
        {
            return;
        }

        // The clipboard's words are most often there at once; short ones are left to the text box. Words not there yet are read, then
        // typed or attached here.
        Windows.Foundation.IAsyncOperation<string> reading = data.GetTextAsync();
        if (reading.Status == Windows.Foundation.AsyncStatus.Completed && !PastedText.IsLong(reading.GetResults()))
        {
            return;
        }

        args.Handled = true;
        Faults.Run(async () => PasteText(await reading, plain: false));
    }

    /// <summary>Ctrl+Shift+V: the clipboard's words into the input as they are, however long (row D-P8-120).</summary>
    private async Task PastePlainAsync()
    {
        Windows.ApplicationModel.DataTransfer.DataPackageView data = Windows.ApplicationModel.DataTransfer.Clipboard.GetContent();
        if (data.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text))
        {
            PasteText(await data.GetTextAsync(), plain: true);
        }
    }

    /// <summary>
    /// Pastes <paramref name="text"/> as the owner asked (row D-P8-120), the one place a paste of words is decided: into the input at the
    /// caret when <paramref name="plain"/> or when it is short; otherwise kept where pasted pictures are kept and put on the message as a
    /// document. One that cannot be kept goes into the input, so nothing pasted is lost.
    /// </summary>
    internal void PasteText(string text, bool plain)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (plain || !PastedText.IsLong(text) || Context?.Shell.Conversation is not { } conversation || PastedTexts.Shared is not { } store)
        {
            Insert(text);
            return;
        }

        string kept = PastedText.Normalize(text);
        try
        {
            conversation.Attachments.Paste(kept, store.Keep(kept));
        }
        catch (Exception refused) when (refused is IOException or UnauthorizedAccessException)
        {
            Faults.Record(refused, "pasted text");
            Insert(text);
            return;
        }

        Composer.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
    }

    /// <summary>Types <paramref name="text"/> into the input in place of what is selected, the caret after it.</summary>
    private void Insert(string text)
    {
        int start = Composer.SelectionStart;
        int kept = Composer.Text.Length - Composer.SelectionLength;
        Composer.SelectedText = text;
        Composer.Select(start + Math.Max(0, Composer.Text.Length - kept), 0);
        Composer.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
    }

    /// <summary>A long paste's row: its text, read-only, in a quiet flyout anchored to it.</summary>
    private void OnPastedOpen(object sender, Microsoft.UI.Xaml.RoutedEventArgs _)
    {
        if (sender is Microsoft.UI.Xaml.FrameworkElement { Tag: AttachedFile { Pasted: { } text } file } row)
        {
            PastedViewer.Open(row, file.Name, text);
        }
    }

    /// <summary>Delete or Backspace on a long paste's row takes it off, as its × does.</summary>
    private void OnPastedKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key is VirtualKey.Delete or VirtualKey.Back && sender is Microsoft.UI.Xaml.FrameworkElement { Tag: AttachedFile file })
        {
            args.Handled = true;
            Unattach(file);
        }
    }

    /// <summary>A long paste's menu: read it, put it into the message as text, or remove it.</summary>
    private void OnPastedMenu(Microsoft.UI.Xaml.UIElement sender, Microsoft.UI.Xaml.Input.ContextRequestedEventArgs args)
    {
        if (sender is not Microsoft.UI.Xaml.FrameworkElement { Tag: AttachedFile { Pasted: { } text } file } row)
        {
            return;
        }

        args.Handled = true;
        var menu = new MenuFlyout();
        menu.Items.Add(MenuItem("Read it", "composer.attachments.pasted.read", () => PastedViewer.Open(row, file.Name, text)));
        menu.Items.Add(MenuItem("Put into the message as text", "composer.attachments.pasted.inline", () => PutInline(file)));
        menu.Items.Add(MenuItem("Remove", "composer.attachments.pasted.remove", () => Unattach(file)));
        if (args.TryGetPosition(row, out Windows.Foundation.Point at))
        {
            menu.ShowAt(row, at);
        }
        else
        {
            menu.ShowAt(row);
        }
    }

    /// <summary>"Put into the message as text": the paste's words at the caret, and its document off the message.</summary>
    internal void PutInline(AttachedFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (file.Pasted is { } text)
        {
            Unattach(file);
            Insert(text);
        }
    }

    private static MenuFlyoutItem MenuItem(string text, string id, Action invoked)
    {
        var item = new MenuFlyoutItem { Text = text };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(item, id);
        item.Click += (_, _) => invoked();
        return item;
    }

    private void OnAttachedChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args) => ShowAttached();

    private void OnAttachedItems(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args) => ShowAttached();

    private void ShowAttached()
    {
        string problem = _attached?.Problem ?? string.Empty;
        AttachedProblem.Text = problem;
        AttachedProblem.Visibility = problem.Length > 0 ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
        AttachedStrip.Visibility = _attached is { IsShown: true } ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
    }

    /// <summary>An attached file's ×: it is taken off the message before it is sent.</summary>
    private void OnUnattach(object sender, Microsoft.UI.Xaml.RoutedEventArgs _)
    {
        if (sender is Microsoft.UI.Xaml.FrameworkElement { Tag: AttachedFile file })
        {
            Unattach(file);
        }
    }

    /// <summary>Takes <paramref name="file"/> off the message; a long paste's kept copy goes with it (row D-P8-120).</summary>
    private void Unattach(AttachedFile file)
    {
        _attached?.Remove(file);
        if (file.IsPasted)
        {
            PastedTexts.Shared?.Forget(file.FullPath);
        }

        Composer.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
    }

    /// <summary>The controls under the message box: the model, and whether Plan or Goal is armed for the next message.</summary>
    internal ComposerControls? Controls => _controls;

    /// <summary>Attaches <paramref name="paths"/> to the message of the session open now, by the Host's rules for its folder.</summary>
    private async Task AttachPathsAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0 || Context?.Shell is not { Conversation: { } conversation, SelectedSession: { } session })
        {
            return;
        }

        IReadOnlyList<(string Path, long Bytes, bool IsText, bool IsImage)> files = await AttachFiles.ReadAsync(paths).ConfigureAwait(true);
        ShowBlind();
        conversation.Attachments.Add(files, session.WorkspacePath, session.IsChat);
        Composer.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
    }

    private void Accept(Microsoft.UI.Xaml.DragEventArgs args)
    {
        if (Composer.IsEnabled && args.DataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems))
        {
            args.AcceptedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
            args.DragUIOverride.Caption = "Attach to the message";
            args.DragUIOverride.IsGlyphVisible = false;
        }
    }

    private async Task DroppedAsync(Windows.ApplicationModel.DataTransfer.DataPackageView data)
    {
        if (!Composer.IsEnabled || !data.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems))
        {
            return;
        }

        IReadOnlyList<Windows.Storage.IStorageItem> items = await data.GetStorageItemsAsync();
        await AttachPathsAsync([.. items.OfType<Windows.Storage.StorageFile>().Select(static file => file.Path)]).ConfigureAwait(true);
    }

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
            Context?.Shell.Conversation?.Queue.Remove(item);
        }
    }

    /// <summary>
    /// Attach: Windows' own file picker; the files chosen are attached to the message, sent with it as
    /// the Host reads them (<c>prompt.send</c>'s <c>Attachments</c>), never pasted into its words.
    /// </summary>
    private async Task AttachAsync()
    {
        if (Context is not { } context)
        {
            return;
        }

        var picker = new Windows.Storage.Pickers.FileOpenPicker { ViewMode = Windows.Storage.Pickers.PickerViewMode.List, CommitButtonText = "Attach" };

        // Any file may be chosen: the composer says plainly which it cannot take, text files and images alike.
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, context.Commands.Handle);
        IReadOnlyList<Windows.Storage.StorageFile> files = await picker.PickMultipleFilesAsync();
        await AttachPathsAsync([.. files.Select(static file => file.Path)]).ConfigureAwait(true);
    }

    /// <summary>Stops the session's running turn through the Host (<c>turn.stop</c>), whoever sent it.</summary>
    private void Stop()
    {
        if (Context?.Shell.Conversation is { IsRunning: true } conversation)
        {
            Faults.Run(conversation.StopAsync);
        }
    }

    /// <summary>
    /// Enter sends, or queues while a turn runs, and so does Ctrl+Enter; Shift+Enter is a new line, which the text box adds itself.
    /// Esc stops a running turn when nothing else is open. Ctrl+Shift+V pastes words into the input however long they are (row D-P8-120).
    /// </summary>
    private void OnComposerKey(object _, KeyRoutedEventArgs args)
    {
        bool shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);
        if (args.Key == VirtualKey.Enter && !shift)
        {
            args.Handled = true;
            Send();
        }
        else if (args.Key == VirtualKey.V && shift && InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down))
        {
            args.Handled = true;
            Faults.Run(PastePlainAsync);
        }
        else if (args.Key == VirtualKey.Escape && Context?.Shell.Conversation is { IsRunning: true })
        {
            args.Handled = true;
            Stop();
        }
    }
}
