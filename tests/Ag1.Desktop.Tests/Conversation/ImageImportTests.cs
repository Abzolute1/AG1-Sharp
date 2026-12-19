using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Conversation;

public sealed class ImageImportTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(ImageStudio.MaxFileBytes, false)]
    [InlineData(ImageStudio.MaxFileBytes + 1, true)]
    [InlineData(ImageStudio.MaxImportBytes, true)]
    public async Task A_local_photo_fits_in_one_or_two_bounded_messages(int length, bool split)
    {
        var canvas = new ImageCanvasBody(3, 2, new byte[] { 1 }, 3, 2, new byte[24], false);
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer(ImageMethods.Stage, new EmptyBody())
            .Answer(ImageMethods.Prepare, canvas));
        byte[] file = new byte[length];
        file[0] = 12;
        file[^1] = 75;
        var client = new ImageEditorClient(host.Connection);
        ImageCanvasBody result = await client.OpenAsync(file, Ct);
        Assert.Equal((3, 2), (result.Width, result.Height));
        Assert.Equal(split ? 1 : 0, host.Count(ImageMethods.Stage));
        var last = IpcBody.Decode<ImagePrepareBody>(Assert.Single(host.Calls, static c => c.Method is ImageMethods.Prepare).Body);
        Assert.Equal((byte)75, last.File.Span[^1]);
        if (split)
        {
            var first = IpcBody.Decode<ImagePrepareBody>(Assert.Single(host.Calls, static c => c.Method is ImageMethods.Stage).Body);
            Assert.True(first.Transfer > 0);
            Assert.Equal(first.Transfer, last.Transfer);
            Assert.Equal(length / 2, first.File.Length);
            Assert.Equal(length, first.File.Length + last.File.Length);
            Assert.Equal((byte)12, first.File.Span[0]);
        }
        else
        {
            Assert.Null(last.Transfer);
            Assert.Equal(length, last.File.Length);
        }
    }

    [Fact]
    public async Task Empty_oversize_and_cancelled_imports_do_not_start_a_transfer()
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static _ => { });
        var client = new ImageEditorClient(host.Connection);
        await Assert.ThrowsAsync<IOException>(() => client.OpenAsync(ReadOnlyMemory<byte>.Empty, Ct));
        await Assert.ThrowsAsync<IOException>(() => client.OpenAsync(new byte[ImageStudio.MaxImportBytes + 1], Ct));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.OpenAsync(new byte[10], new CancellationToken(canceled: true)));
        Assert.Equal(0, host.Count(ImageMethods.Stage) + host.Count(ImageMethods.Prepare));
    }
}
