using System.Runtime.InteropServices;
using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Ag1.Desktop.Views;

/// <summary>Follows one draft at a time and applies asynchronous clipboard and picker results to that draft only.</summary>
internal sealed class ComposerAttachments(ComposerView view, ItemsControl filesView, TextBlock problemText, StackPanel strip) : IDisposable
{
    private Attachments? _attached;
    private bool _disposed;

    private TextBox Composer => view.Composer;
    private ShellContext? Context => _disposed ? null : view.Context;

    public void Dispose()
    {
        _disposed = true;
        Detach();
    }

    private void Detach()
    {
        if (_attached is { } old)
        {
            old.PropertyChanged -= OnAttachedChanged;
            old.Items.CollectionChanged -= OnAttachedItems;
            _attached = null;
        }
    }

    /// <summary>Shows the attached files of the session open now, and why one was not attached.</summary>
    internal void FollowAttachments()
    {
        Detach();
        _attached = Context?.Shell.Conversation?.Attachments;
        filesView.ItemsSource = _attached?.Items;
        if (_attached is { } attached)
        {
            attached.PropertyChanged += OnAttachedChanged;
            attached.Items.CollectionChanged += OnAttachedItems;
        }

        ShowBlind();
        ShowAttached();
    }

    /// <summary>Tells the attached files whether the model chosen now cannot see images, as the Host states it (images of 2026-12-04).</summary>
    internal void ShowBlind()
    {
        if (_attached is { } attached)
        {
            attached.Blind = view.Controls is { ModelRead: true, CurrentModel: { Vision: false } model } ? model.Name : null;
        }
    }

    /// <summary>An attached image's thumbnail is made once its box is placed.</summary>
    internal void OnThumbnailLoaded(object sender, Microsoft.UI.Xaml.RoutedEventArgs _)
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
    internal void OnComposerPaste(object _, TextControlPasteEventArgs args)
    {
        if (view.ImageSessions?.Editing == true)
        {
            return;
        }

        if (ComposerImages.ClipboardContent() is not { } data)
        {
            return;
        }

        ConversationViewModel? origin = Context?.Shell.Conversation;
        if (ComposerImages.Attaches(data))
        {
            args.Handled = true;
            Faults.Run(() => PasteFilesAsync(data, origin));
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
        Faults.Run(async () => PasteInto(origin, await reading, plain: false));
    }

    private void PasteInto(ConversationViewModel? origin, string text, bool plain)
    {
        if (origin is not null && ReferenceEquals(origin, Context?.Shell.Conversation))
        {
            PasteText(text, plain);
        }
    }

    private async Task PasteFilesAsync(Windows.ApplicationModel.DataTransfer.DataPackageView data, ConversationViewModel? origin)
    {
        try
        {
            IReadOnlyList<string> paths = await ComposerImages.PathsAsync(data, TimeProvider.System).ConfigureAwait(true);
            if (origin is not null && ReferenceEquals(origin, Context?.Shell.Conversation) && view.ImageSessions?.Editing != true)
            {
                await AttachPathsAsync(paths).ConfigureAwait(true);
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or COMException or ArgumentException or NotSupportedException)
        {
            if (origin is not null && ReferenceEquals(origin, Context?.Shell.Conversation))
            {
                origin.Attachments.Refuse(error is InvalidDataException
                    ? "Choose an image up to 20 MB."
                    : "AG1 couldn’t read the clipboard. Try attaching a file from your PC.");
            }
        }
    }

    /// <summary>Ctrl+Shift+V: the clipboard's words into the input as they are, however long (row D-P8-120).</summary>
    internal async Task PastePlainAsync()
    {
        if (ComposerImages.ClipboardContent() is not { } data)
        {
            return;
        }

        if (data.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text))
        {
            PasteInto(Context?.Shell.Conversation, await data.GetTextAsync(), plain: true);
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
        if (_disposed)
        {
            return;
        }

        if (plain || view.ImageSessions?.Editing == true || !PastedText.IsLong(text) || Context?.Shell.Conversation is not { } conversation || PastedTexts.Shared is not { } store)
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
    internal void OnPastedOpen(object sender, Microsoft.UI.Xaml.RoutedEventArgs _)
    {
        if (sender is Microsoft.UI.Xaml.FrameworkElement { Tag: AttachedFile { Pasted: { } text } file } row)
        {
            PastedViewer.Open(row, file.Name, text);
        }
    }

    /// <summary>Delete or Backspace on a long paste's row takes it off, as its × does.</summary>
    internal void OnPastedKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key is VirtualKey.Delete or VirtualKey.Back && sender is Microsoft.UI.Xaml.FrameworkElement { Tag: AttachedFile file })
        {
            args.Handled = true;
            Unattach(file);
        }
    }

    /// <summary>A long paste's menu: read it, put it into the message as text, or remove it.</summary>
    internal void OnPastedMenu(Microsoft.UI.Xaml.UIElement sender, Microsoft.UI.Xaml.Input.ContextRequestedEventArgs args)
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
        if (file.Pasted is { } text && IsCurrent(file))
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
        problemText.Text = problem;
        problemText.Visibility = problem.Length > 0 ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
        strip.Visibility = _attached is { IsShown: true } ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
    }

    /// <summary>An attached file's ×: it is taken off the message before it is sent.</summary>
    internal void OnUnattach(object sender, Microsoft.UI.Xaml.RoutedEventArgs _)
    {
        if (sender is Microsoft.UI.Xaml.FrameworkElement { Tag: AttachedFile file })
        {
            Unattach(file);
        }
    }

    /// <summary>Takes <paramref name="file"/> off the message; a long paste's kept copy goes with it (row D-P8-120).</summary>
    // The flyout may remain open while the user switches or sends the draft.
    private bool IsCurrent(AttachedFile file) => _attached?.Items.Any(item => ReferenceEquals(item, file)) == true;

    private void Unattach(AttachedFile file)
    {
        if (!IsCurrent(file))
        {
            return;
        }

        _attached!.Remove(file);
        if (file.IsPasted)
        {
            PastedTexts.Shared?.Forget(file.FullPath);
        }

        Composer.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
    }

    /// <summary>Attaches <paramref name="paths"/> to the message of the session open now, by the Host's rules for its folder.</summary>
    internal async Task AttachPathsAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0 || Context?.Shell is not { Conversation: { } conversation, SelectedSession: { } session })
        {
            return;
        }

        IReadOnlyList<(string Path, long Bytes, bool IsText, bool IsImage)> files = await AttachFiles.ReadAsync(paths).ConfigureAwait(true);
        if (!ReferenceEquals(conversation, Context?.Shell.Conversation) || !string.Equals(session.SessionId, Context?.Shell.SelectedSession?.SessionId, StringComparison.Ordinal))
        {
            return;
        }

        conversation.Attachments.Add(files, session.WorkspacePath, session.IsChat);
        ShowBlind();
        Composer.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
    }

    internal void Accept(Microsoft.UI.Xaml.DragEventArgs args)
    {
        if (view.ImageSessions?.Editing != true && Composer.IsEnabled && args.DataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems))
        {
            args.AcceptedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
            args.DragUIOverride.Caption = "Attach to the message";
            args.DragUIOverride.IsGlyphVisible = false;
        }
    }

    internal async Task DroppedAsync(Windows.ApplicationModel.DataTransfer.DataPackageView data)
    {
        if (view.ImageSessions?.Editing == true || !Composer.IsEnabled || !data.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems))
        {
            return;
        }

        ConversationViewModel? origin = Context?.Shell.Conversation;
        IReadOnlyList<Windows.Storage.IStorageItem> items = await data.GetStorageItemsAsync();
        if (origin is null || !ReferenceEquals(origin, Context?.Shell.Conversation))
        {
            return;
        }
        await AttachPathsAsync([.. items.OfType<Windows.Storage.StorageFile>().Select(static file => file.Path)]).ConfigureAwait(true);
    }

    /// <summary>
    /// Attach: Windows' own file picker; the files chosen are attached to the message, sent with it as
    /// the Host reads them (<c>prompt.send</c>'s <c>Attachments</c>), never pasted into its words.
    /// </summary>
    internal async Task AttachAsync()
    {
        if (Context is not { } context)
        {
            return;
        }

        var picker = new Windows.Storage.Pickers.FileOpenPicker { ViewMode = Windows.Storage.Pickers.PickerViewMode.List, CommitButtonText = "Attach" };

        // Any file may be chosen: the composer says plainly which it cannot take, text files and images alike.
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, context.Commands.Handle);
        ConversationViewModel? origin = context.Shell.Conversation;
        IReadOnlyList<Windows.Storage.StorageFile> files = await picker.PickMultipleFilesAsync();
        if (origin is null || !ReferenceEquals(origin, Context?.Shell.Conversation))
        {
            return;
        }
        await AttachPathsAsync([.. files.Select(static file => file.Path)]).ConfigureAwait(true);
    }
}
