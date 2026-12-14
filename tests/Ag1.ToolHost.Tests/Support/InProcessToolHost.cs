using System.IO.Pipelines;
using Ag1.Domain.Containment;
using Ag1.Testing;
using Ag1.ToolHost.Server;

namespace Ag1.ToolHost.Tests.Support;

/// <summary>A tool host server in this process, joined to a <see cref="HostEnd"/> by two in-memory pipes.</summary>
internal sealed class InProcessToolHost : IAsyncDisposable
{
    private readonly Pipe _toToolHost = new();
    private readonly Pipe _fromToolHost = new();
    private readonly ToolHostServer _server;
    private readonly Stream _hostWrites;

    public InProcessToolHost(ToolBench bench, ContainmentTier tier = ContainmentTier.Write, params Execution.ITool[] more)
    {
        _hostWrites = _toToolHost.Writer.AsStream();
        Host = new HostEnd(_hostWrites, _fromToolHost.Reader.AsStream());
        _server = new ToolHostServer(_toToolHost.Reader.AsStream(), _fromToolHost.Writer.AsStream(), bench.CreateRunner(tier, more), new SeededRandomSource(7), TimeProvider.System, "test-1.0");
        Exit = Task.Run(() => _server.RunAsync(CancellationToken.None));
    }

    /// <summary>The Host's end of the channel.</summary>
    public HostEnd Host { get; }

    /// <summary>The exit code the tool host process would end with.</summary>
    public Task<int> Exit { get; }

    /// <summary>Closes the Host's sending direction, as a Host that goes away does.</summary>
    public async Task CloseAsync() => await _hostWrites.DisposeAsync();

    public async ValueTask DisposeAsync()
    {
        await CloseAsync();
        await Exit.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        _server.Dispose();
    }
}
