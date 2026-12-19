using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Testing.Manifest;

namespace Ag1.Desktop.Tests.Shell;

public sealed class ImageServerControlTests
{
    [Fact]
    public async Task A_live_port_overrides_just_this_window_without_changing_the_saved_server_or_consent()
    {
        string root = TestManifest.CreateFolder("ag1s-image-switch-");
        try
        {
            string file = DisplayPreferences.FileIn(root);
            var settings = DisplayPreferences.Load(file);
            settings.Images = new ImagePreferences(41725);
            using var child = new Server(53920);
            using var engine = new ImageServerControl(_ => child.Ready);
            settings.ImageEngine = engine;
            Assert.False(engine.Active);
            Assert.Equal("Start", engine.Action);
            Assert.Equal(41725, settings.ImagesForSend.Port);
            await engine.ToggleAsync();
            Assert.Equal("Stop", engine.Action);
            Assert.Equal(child.Port, settings.ImagesForSend.Port);
            Assert.Null(settings.ImagesForSend.ChatTool());
            settings.Images = settings.Images with { LocalChat = true, LocalSize = 2 };
            Assert.Equal(child.Port, settings.ImagesForSend.ChatTool()!.LocalPort);
            Assert.Null(settings.ImagesForSend.ChatTool()!.OpenAiModel);
            Assert.Equal(41725, settings.ImagePort);
            Assert.Equal(settings.Images, DisplayPreferences.Load(file).ImagesForSend);

            child.Listening = false;
            Assert.Equal(0, settings.ImagesForSend.Port);
            Assert.Equal(0, settings.ImagesForSend.ChatTool()!.LocalPort);
            Assert.Equal("Dismiss", engine.Action);
            await engine.ToggleAsync();
            Assert.Equal(1, child.Stops);
            Assert.Equal(41725, settings.ImagesForSend.Port);
        }
        finally
        {
            TestManifest.DeleteFolder(root);
        }
    }

    [Fact]
    public async Task Cancel_then_restart_cannot_be_overwritten_by_a_late_start()
    {
        TaskCompletionSource<IImageServerProcess> waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var late = new Server(55000);
        using var current = new Server(55001);
        int starts = 0;
        using var engine = new ImageServerControl(_ => ++starts == 1 ? waiting.Task : current.Ready);
        Task pending = engine.ToggleAsync();
        Assert.Equal("Cancel", engine.Action);
        Assert.Equal(0, engine.RequestPort);
        await engine.ToggleAsync();
        Assert.Null(engine.RequestPort);
        await engine.ToggleAsync();
        waiting.SetResult(late);
        await pending;
        Assert.Equal(1, late.Stops);
        Assert.Equal(0, current.Stops);
        Assert.Equal(current.Port, engine.RequestPort);
        await engine.ToggleAsync();
        Assert.Equal(1, current.Stops);
        Assert.Null(engine.RequestPort);
    }

    [Fact]
    public async Task Closing_the_window_cancels_verification_and_releases_the_late_child()
    {
        TaskCompletionSource<IImageServerProcess> waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var late = new Server(55000);
        CancellationToken seen = default;
        var engine = new ImageServerControl(stop =>
        {
            seen = stop;
            return waiting.Task;
        });

        Task result = engine.ToggleAsync();
        engine.Dispose();
        Assert.True(seen.IsCancellationRequested);
        waiting.SetResult(late);
        await result;
        Assert.Null(engine.RequestPort);
        Assert.Equal(1, late.Stops);
        await Assert.ThrowsAsync<ObjectDisposedException>(engine.ToggleAsync);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(65536, true)]
    [InlineData(53789, false)]
    public async Task An_unowned_listener_is_never_used(int port, bool claimed)
    {
        using var child = new Server(port) { Listening = claimed };
        using var engine = new ImageServerControl(_ => child.Ready);
        await engine.ToggleAsync();
        Assert.Equal(1, child.Stops);
        Assert.Equal(0, engine.RequestPort);
        Assert.Equal("Dismiss", engine.Action);
        await engine.ToggleAsync();
        Assert.Null(engine.RequestPort);
    }

    [Fact]
    public async Task Verification_failure_never_falls_back_to_an_external_server()
    {
        using var engine = new ImageServerControl(_ => throw new InvalidDataException("private path"));
        await engine.ToggleAsync();
        Assert.Equal(0, engine.RequestPort);
        Assert.DoesNotContain("private path", engine.Description, StringComparison.Ordinal);
        Assert.Contains("verify", engine.Description, StringComparison.Ordinal);
        await engine.ToggleAsync();
        Assert.Null(engine.RequestPort);
    }

    private sealed class Server(int port) : IImageServerProcess
    {
        public int Port { get; } = port;
        public Task<IImageServerProcess> Ready => Task.FromResult<IImageServerProcess>(this);
        public bool Listening { get; set; } = true;
        public int Stops { get; private set; }
        public void Dispose() => Stops++;
    }
}
