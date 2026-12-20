using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views;

/// <summary>
/// The transcript's host (C13; v11 stage B, the 760 px column): the turns' blocks in a virtualised repeater, earlier turns on
/// request, and "Jump to latest". The repeater's views come from <see cref="Transcript.TranscriptFactory"/>; the window's
/// <see cref="FollowRule"/> drives the scroll from <see cref="ConversationScroll"/>.
/// </summary>
/// <remarks>
/// An <see cref="ItemsRepeater"/> rather than a <c>ListView</c>: the transcript is read, not selected, so it needs no item
/// containers, selection, or their focus and hover visuals to undo; the repeater realises only the blocks near the view,
/// recycles their views by kind, and registers them as scroll anchors, which is what keeps the reader's place. Its layout is
/// <see cref="Transcript.TranscriptLayout"/>, not the stack layout, whose estimates moved the view under the reader (plan revision 149).
/// </remarks>
internal sealed partial class ConversationView : UserControl
{
    public ConversationView()
    {
        InitializeComponent();
        Repeater.ItemTemplate = new Transcript.TranscriptFactory();
        Repeater.Layout = new Transcript.TranscriptLayout(spacing: 16);
#if DEBUG
        // The scroll tests' comparison with the layout this one replaced, in a debug build's unseen window only.
        if (string.Equals(Environment.GetEnvironmentVariable("AG1S_DESKTOP_STACK_LAYOUT"), "1", StringComparison.Ordinal) && string.Equals(Environment.GetEnvironmentVariable("AG1S_DESKTOP_UNSEEN"), "1", StringComparison.Ordinal))
        {
            Repeater.Layout = new StackLayout { Spacing = 16 };
        }
#endif
    }

    /// <summary>The window's shared state; null until the window attaches it.</summary>
    internal ShellContext? Context { get; private set; }

    /// <summary>Attaches the window's state and wires the earlier turns' button.</summary>
    internal void Attach(ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Context = context;
        EarlierButton.Click += (_, _) => Faults.Run(() => context.Shell.Conversation?.LoadEarlierAsync(CancellationToken.None) ?? Task.CompletedTask);
        Bindings.Update();
    }

    /// <summary>Opens the latest change to <paramref name="path"/> in its row and brings it into view (the Changes panel's Review).</summary>
    internal void RevealChange(string path, FollowRule follow)
    {
        if (Context?.Shell.Conversation?.Transcript.Reveal(path) is { } change)
        {
            // Opening the group changes the scroll extent. A pending follow-to-end must not undo this navigation.
            follow.ReadEarlier();
            var group = Repeater.GetOrCreateElement(change.Index);
            ConversationScroll.UpdateLayout();
            var target = group is Transcript.WorkView work ? work.ChangeTarget(change.Row) : group;
            target.StartBringIntoView(new Microsoft.UI.Xaml.BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = Motion.Enabled });
        }
    }
}
