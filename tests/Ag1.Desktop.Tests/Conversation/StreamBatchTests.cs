using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// The stream's batching (plan revision 87, design notes C32): what arrives between two passes of the UI
/// thread is shown in one pass, a turn's consecutive pieces of text or of thinking as one change, and every change in the
/// order it arrived.
/// </summary>
public sealed class StreamBatchTests
{
    [Fact]
    public void What_arrives_between_two_passes_is_shown_in_one_pass_in_its_order()
    {
        var ui = new QueuedUi();
        var shown = new List<string>();
        var batch = new StreamBatch(ui, (turn, text) => shown.Add($"text {turn} {text}"), (turn, text) => shown.Add($"thinking {turn} {text}"));

        batch.Thinking("t1", "Let ");
        batch.Thinking("t1", "me see.");
        batch.Text("t1", "The ");
        batch.Text("t1", "notes ");
        batch.Then(() => shown.Add("tool"));
        batch.Text("t1", "say three.");
        batch.Text("t2", "Next.");

        Assert.Single(ui.Posted);
        Assert.Empty(shown);
        ui.RunAll();
        Assert.Equal(["thinking t1 Let me see.", "text t1 The notes ", "tool", "text t1 say three.", "text t2 Next."], shown);

        // The next piece asks for a pass of its own.
        batch.Text("t2", " Done.");
        Assert.Single(ui.Posted);
        ui.RunAll();
        Assert.Equal("text t2  Done.", shown[^1]);
    }

    [Fact]
    public void A_clearing_never_overtakes_text_that_arrived_after_it()
    {
        var ui = new QueuedUi();
        var live = new List<string>();
        var batch = new StreamBatch(ui, (_, text) => live.Add(text), (_, _) => { });

        batch.Text("t1", "before");
        batch.Then(live.Clear);
        batch.Text("t1", "after");
        ui.RunAll();

        Assert.Equal(["after"], live);
    }

    private sealed class QueuedUi : IUiDispatcher
    {
        public List<Action> Posted { get; } = [];

        public void Post(Action action) => Posted.Add(action);

        public void RunAll()
        {
            Action[] run = [.. Posted];
            Posted.Clear();
            foreach (Action action in run)
            {
                action();
            }
        }
    }
}
