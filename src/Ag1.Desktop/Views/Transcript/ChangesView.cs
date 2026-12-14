using System.Collections.Specialized;
using System.Globalization;
using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// The files a turn changed (C26; v11): one inline diff block per file, kept in step with the block's files, and what the Host
/// says of files beyond those listed and of commands whose changes are not tracked. The group is named by its one line, for
/// example "Changed 2 files · +5 −0".
/// </summary>
internal sealed class ChangesView : BlockView
{
    private readonly StackPanel _files = new() { Spacing = 8 };
    private readonly TextBlock _more = Ui.Text("Ag1TextCaption");
    private readonly TextBlock _commands = Ui.Text("Ag1TextCaption");
    private readonly List<FileChangeView> _views = [];
    private ChangesBlock? _changes;

    public ChangesView()
    {
        var layout = new StackPanel { Spacing = 8 };
        layout.Children.Add(_files);
        layout.Children.Add(_more);
        layout.Children.Add(_commands);
        Children.Add(layout);
    }

    protected override void Show(TranscriptBlock block)
    {
        var changes = (ChangesBlock)block;
        if (!ReferenceEquals(changes, _changes))
        {
            if (_changes is { } old)
            {
                old.Files.CollectionChanged -= OnFiles;
            }

            _changes = changes;
            changes.Files.CollectionChanged += OnFiles;
        }

        Files();
        Changed(block, null);
    }

    protected override void Changed(TranscriptBlock block, string? property)
    {
        var changes = (ChangesBlock)block;
        _more.Text = changes.MoreNote;
        _more.Visibility = changes.MoreNote.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _commands.Text = changes.CommandsNote;
        _commands.Visibility = changes.CommandsNote.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetAutomationId(this, changes.AutomationId);
        AutomationProperties.SetName(this, changes.Summary);
    }

    protected override void Release(TranscriptBlock block)
    {
        ((ChangesBlock)block).Files.CollectionChanged -= OnFiles;
        _changes = null;
        foreach (FileChangeView view in _views)
        {
            view.Unbind();
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    private void OnFiles(object? sender, NotifyCollectionChangedEventArgs args) => Files();

    private void Files()
    {
        if (_changes is not { } changes)
        {
            return;
        }

        while (_views.Count < changes.Files.Count)
        {
            var view = new FileChangeView();
            _views.Add(view);
            _files.Children.Add(view.Element);
        }

        while (_views.Count > changes.Files.Count)
        {
            _views[^1].Unbind();
            _files.Children.Remove(_views[^1].Element);
            _views.RemoveAt(_views.Count - 1);
        }

        for (int index = 0; index < _views.Count; index++)
        {
            _views[index].Bind(changes.Files[index], string.Create(CultureInfo.InvariantCulture, $"{changes.AutomationId}.{index}"));
        }
    }
}
