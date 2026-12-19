using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Testing.Manifest;

namespace Ag1.Desktop.Tests.Shell;

public sealed class QwenImageBundleTests : IDisposable
{
    private readonly string _root = TestManifest.CreateFolder("ag1s-image-bundle-");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly byte[] Content = [2, 5, 8];
    private static readonly QwenImageManifest.Entry Sample = new("bin/test.dat", Content.Length, Convert.ToHexString(SHA256.HashData(Content)));

    public void Dispose() => TestManifest.DeleteFolder(_root);

    [Fact]
    public void A_verified_file_cannot_be_replaced_until_the_server_closes()
    {
        string path = Prepare();
        using (QwenImageBundle data = QwenImageBundle.Open(_root, [Sample], Ct))
        {
            Assert.Throws<IOException>(() => File.WriteAllBytes(path, [1]));
            Assert.Throws<InvalidDataException>(() => data.CommandLine(55334));
        }

        File.WriteAllBytes(path, [1]);
        Assert.Throws<InvalidDataException>(() => QwenImageBundle.Open(_root, [Sample], Ct));
        File.WriteAllBytes(path, [3, 4, 5]);
        Assert.Throws<InvalidDataException>(() => QwenImageBundle.Open(_root, [Sample], Ct));
        File.WriteAllBytes(path, Content);
        File.WriteAllText(Path.Combine(_root, "bin", "new.dll"), "unexpected");
        Assert.Throws<InvalidDataException>(() => QwenImageBundle.Open(_root, [Sample], Ct));
    }

    [Fact]
    public void A_cancelled_check_leaves_the_bundle_unlocked()
    {
        string path = Prepare();
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => QwenImageBundle.Open(_root, [Sample], stop.Token));
        File.WriteAllBytes(path, [7]);
    }

    [Fact]
    public void A_location_must_be_below_local_app_data_and_cannot_be_a_command()
    {
        string inner = Directory.CreateDirectory(Path.Combine(_root, "models with spaces")).FullName;
        Assert.Equal(inner, QwenImageBundle.Resolve(_root, inner));
        foreach (string invalid in new[] { _root, "bin", "../models", @"\\server\share\images", inner + ":settings", inner + "\" --port 1000", inner + "\r\nother", Path.Combine(_root, "..", "models") })
        {
            Assert.Throws<InvalidDataException>(() => QwenImageBundle.Resolve(_root, invalid));
        }
    }

    [Fact]
    public void The_approved_installation_has_one_program_and_four_pinned_weights()
    {
        var files = QwenImageManifest.Files;
        Assert.Equal(22, files.Count);
        Assert.Equal(files.Count, files.Select(static entry => entry.File).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Single(files, static entry => entry.File.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(["--diffusion-model", "--llm", "--llm_vision", "--vae"], files.Select(static row => row.Option).OfType<string>(), StringComparer.Ordinal);
        Assert.All(files, entry =>
        {
            Assert.True(entry.Length > 0);
            Assert.Equal(32, Convert.FromHexString(entry.Sha256).Length);
            Assert.False(Path.IsPathRooted(entry.File));
            Assert.DoesNotContain("..", entry.File, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void A_different_process_or_a_wildcard_listener_cannot_claim_the_port()
    {
        byte[] table = new byte[28];
        BinaryPrimitives.WriteUInt32LittleEndian(table, 1);
        BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(4), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(8), 0x0100007f);
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(12), 52001);
        BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(24), 391);
        Assert.True(LocalImageListener.Contains(table, 391, 52001));
        Assert.False(LocalImageListener.Contains(table, 390, 52001));
        Assert.False(LocalImageListener.Contains(table, 391, 52000));
        Assert.False(LocalImageListener.Contains(table.AsSpan(0, 27), 391, 52001));
        BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(8), 0);
        Assert.False(LocalImageListener.Contains(table, 391, 52001));
    }

    [Fact]
    public void A_real_listener_must_match_its_owner_and_disappears_on_stop()
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        int port = ((IPEndPoint)server.LocalEndpoint).Port;
        uint owner = (uint)Environment.ProcessId;
        Assert.True(LocalImageListener.OwnsListener(owner, port));
        Assert.False(LocalImageListener.OwnsListener(owner + 1, port));
        server.Stop();
        Assert.False(LocalImageListener.OwnsListener(owner, port));
    }

    private string Prepare()
    {
        Directory.CreateDirectory(Path.Combine(_root, "bin"));
        Directory.CreateDirectory(Path.Combine(_root, "models"));
        string path = Path.Combine(_root, Sample.File);
        File.WriteAllBytes(path, Content);
        return path;
    }
}
