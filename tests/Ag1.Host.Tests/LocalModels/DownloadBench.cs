using System.Security.Cryptography;
using Ag1.Contracts.Ipc;
using Ag1.Host.LocalModels.Downloads;
using Ag1.Host.Tests.LocalModels.Support;
using Ag1.Testing.Manifest;

namespace Ag1.Host.Tests.LocalModels;

/// <summary>A private download store, release server, and progress recorder for a single test.</summary>
internal sealed class DownloadBench : IDisposable
{
    public const string Url = "https://github.com/ggml-org/llama.cpp/releases/download/b1/file.zip";
    private static readonly string[] Hosts = ["github.com", ".githubusercontent.com"];

    public string Root { get; } = TestManifest.CreateFolder("ag1s-downloads-");
    public FakeReleaseServer Server { get; } = new();
    private readonly List<DownloadBody> _reports = [];
    private readonly Lock _gate = new();
    public byte[] Bytes { get; } = Content(3 * 1024 * 1024 + 123);

    public void Dispose() => TestManifest.DeleteFolder(Root);

    public string Destination => Path.Combine(Root, "staging", "file.zip");

    public static byte[] Content(int length, int seed = 1)
    {
        byte[] bytes = new byte[length];
        for (int index = 0; index < length; index++)
        {
            bytes[index] = (byte)((index * 31) + seed);
        }

        return bytes;
    }

    public static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    public DownloadRecord Record(string? sha256, long extra = 0) =>
        new(string.Empty, "test", "file.zip", "file.zip", DownloadStages.Resolving, [new DownloadFile(Url, "file.zip", Destination, Bytes.Length, sha256)], Hosts, extra, new Dictionary<string, string>(StringComparer.Ordinal), default);

    public DownloadEngine Engine(long freeSpace = long.MaxValue, Func<string, long>? measured = null)
    {
        var engine = new DownloadEngine(Path.Combine(Root, "local"), Server, TimeProvider.System, measured ?? (_ => freeSpace), report =>
        {
            lock (_gate)
            {
                _reports.Add(report);
            }
        });
        engine.Register("test", new NamingFinisher());
        return engine;
    }

    public DownloadBody[] Reports()
    {
        lock (_gate)
        {
            return [.. _reports];
        }
    }

    /// <summary>A finisher that only names what it got.</summary>
    private sealed class NamingFinisher : IDownloadFinisher
    {
        public Task<DownloadOutcome> FinishAsync(DownloadRecord record, Action<string> stage, CancellationToken cancellationToken) =>
            Task.FromResult(new DownloadOutcome(record.Title, $"Finished {record.Title}."));
    }
}
