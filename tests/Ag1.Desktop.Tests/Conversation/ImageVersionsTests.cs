using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;

namespace Ag1.Desktop.Tests.Conversation;

public sealed class ImageVersionsTests
{
    [Fact]
    public void The_blank_canvas_sends_no_file_and_a_local_request_never_carries_cloud_consent()
    {
        var history = new ImageVersions();
        ImageRenderBody local = history.Request(false, "  new scene ", (512, 512), 7860, "ignored", true);
        Assert.Equal(new ImageRenderBody(ImageStudio.Local, "new scene", 512, 512, 7860, null, false), local);
        Assert.False(history.Unsaved);
        Assert.Null(history.Selection);
        Assert.False(history.CanGoBack);
        Assert.False(history.CanGoForward);
    }

    [Fact]
    public void Starting_a_blank_prompt_takes_no_history_slot_even_when_all_images_are_unsaved()
    {
        var history = new ImageVersions();
        history.Move(-1);
        history.Move(1);
        history.Save();
        Assert.Equal(0, history.Count);
        ImageCanvasBody first = Canvas(1);
        history.Add(first, generated: true);
        Assert.False(history.CanGoBack);
        Assert.Equal(1, history.Count);
        history.StartNew();
        history.StartNew();
        history.Save();
        Assert.True(history.Unsaved);
        Assert.True(history.CanGoBack);
        Assert.Null(history.Current);
        Assert.Equal(1, history.Count);
        history.Move(-1);
        Assert.Same(first, history.Current);
        Assert.False(history.CanGoBack);
    }

    [Fact]
    public void Versions_remember_their_selection_and_do_not_remember_consent()
    {
        var history = new ImageVersions();
        ImageCanvasBody upload = Canvas(1);
        history.Add(upload, generated: false);
        Assert.False(history.Unsaved);
        ImageRenderBody whole = history.Request(true, "edit", (512, 512), 7860, "  my-model ", true);
        Assert.Equal(upload.Png, whole.Source);
        Assert.Null(whole.Mask);
        Assert.Null(whole.Port);
        Assert.Equal("my-model", whole.Model);
        Assert.True(whole.SendToOpenAi);
        ImageSelection paint = Assert.IsType<ImageSelection>(history.Selection);
        paint.Begin(2, 2, 1, erase: false);
        paint.End();
        history.Add(Canvas(2), generated: true);
        Assert.True(history.Unsaved);
        Assert.Null(history.Selection!.Snapshot());
        history.Move(-1);
        Assert.True(history.CanGoForward);
        Assert.Same(paint, history.Selection);
        ImageRenderBody edit = history.Request(true, "again", (512, 512), 7860, "another-model", false);
        Assert.Equal(upload.Png, edit.Source);
        Assert.NotNull(edit.Mask);
        Assert.False(edit.SendToOpenAi);
        history.Save();
        Assert.True(history.Unsaved);
        history.Move(1);
        history.Save();
        Assert.False(history.Unsaved);
    }

    [Fact]
    public void The_editor_warns_about_the_oldest_unsaved_result_only_when_it_would_be_evicted()
    {
        var history = new ImageVersions();
        for (int i = 0; i < ImageVersions.Limit; i++)
        {
            Assert.False(history.WouldDiscard);
            history.Add(Canvas((byte)i), generated: true);
        }

        Assert.True(history.WouldDiscard);
        for (int i = 0; i < ImageVersions.Limit; i++)
        {
            history.Move(-1);
        }

        Assert.Equal(0, history.Index);
        history.Save();
        Assert.False(history.WouldDiscard);
        history.StartNew();
        Assert.Null(history.Current);
        Assert.Equal(ImageVersions.Limit, history.Count);
        Assert.False(history.WouldDiscard);
        history.Move(-1);
        Assert.NotNull(history.Current);
        history.Add(Canvas(10), generated: true);
        Assert.True(history.WouldDiscard);
        history.Move(1);
        Assert.False(history.CanGoForward);
    }

    private static ImageCanvasBody Canvas(byte id) => new(8, 8, new byte[] { id }, 8, 8, new byte[8 * 8 * 4], false);
}
