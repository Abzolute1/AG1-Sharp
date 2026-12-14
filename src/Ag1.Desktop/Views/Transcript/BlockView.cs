using System.ComponentModel;
using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// The view of one kind of transcript block (v11 stage B, audit D14). The transcript's repeater makes one per block in view and
/// recycles it for another block of the same kind as the reader scrolls: <see cref="Bind"/> shows a block and follows its
/// changes in place, and <see cref="Unbind"/> lets it go. A view keeps no state of its own; what the reader opened is the
/// block's, so it survives recycling and every read of the Host.
/// </summary>
internal abstract class BlockView : Grid
{
    private TranscriptBlock? _block;

    protected BlockView()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch;
    }

    /// <summary>The block shown; null while the view waits in the pool.</summary>
    protected TranscriptBlock? Block => _block;

    /// <summary>Shows <paramref name="block"/> and follows its changes.</summary>
    public void Bind(TranscriptBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (!ReferenceEquals(block, _block))
        {
            Unbind();
            _block = block;
            block.PropertyChanged += OnChanged;
            Margin = new Thickness(0, block.StartsTurn ? 8 : 0, 0, 0);
        }

        Show(block);
    }

    /// <summary>Lets the block go: the view is about to wait in the pool.</summary>
    public void Unbind()
    {
        if (_block is { } block)
        {
            block.PropertyChanged -= OnChanged;
            _block = null;
            Release(block);
        }
    }

    /// <summary>Shows everything of <paramref name="block"/>.</summary>
    protected abstract void Show(TranscriptBlock block);

    /// <summary>Shows what changed: everything again, unless a view does better.</summary>
    protected virtual void Changed(TranscriptBlock block, string? property) => Show(block);

    /// <summary>Lets go what the view follows of the block beyond its properties.</summary>
    protected virtual void Release(TranscriptBlock block)
    {
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_block is { } block)
        {
            Changed(block, args.PropertyName);
        }
    }

    /// <summary>A row of the app's quiet header: a button over the block's width.</summary>
    protected static Button Header(object content) => new()
    {
        Style = Ui.Style("Ag1QuietButton"),
        Content = content,
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
    };
}
