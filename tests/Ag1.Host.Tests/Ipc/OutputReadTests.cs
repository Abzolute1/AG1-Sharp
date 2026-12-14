using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Preview;
using Ag1.Host.Tests.Images;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;
using Windows.Graphics.Imaging;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// What a session produced, through a real Host (row D-P8-118): <c>outputs.read</c> lists the files the model wrote, one row a file however
/// often it changed, never a file it only read, with the pictures and the drawings its answers showed, newest first, the same after the Host
/// started again; <c>outputs.open</c> opens a page as itself and any other file as numbered text in the pane, and refuses a path that is not
/// one of the session's files or a file that went.
/// </summary>
public sealed class OutputReadTests
{
    private const string Answer = "Here it is: ![Sales](out/chart.png)\n\n```svg\n<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"10\" height=\"10\"><title>Logo</title><rect width=\"10\" height=\"10\"/></svg>\n```\n\nAnd:\n\n```svg\n<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"8\" height=\"8\"><circle r=\"4\"/></svg>\n```";

    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(60);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_outputs_are_each_written_file_once_and_the_answers_pictures_newest_first_also_after_a_restart()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, string root, Ag1.Domain.Ids.SessionId session) = await MakeAsync(bench);
        await owner.DisposeAsync();

        await bench.RestartAsync(() => { });
        TestClient again = await bench.ConnectAsync();
        OutputsBody read = await again.CallAsync<OutputsReadBody, OutputsBody>(OutputMethods.Read, new OutputsReadBody(session));

        Assert.Equal(
            "drawing Drawing 2|drawing Logo|picture Sales|file page.html|file a.txt",
            string.Join('|', read.Outputs.Select(static output => output.Kind + " " + output.Name)));
        Assert.Null(read.More);
        Assert.Equal("page.html|a.txt", string.Join('|', read.Outputs.Where(static output => string.Equals(output.Kind, OutputKinds.File, StringComparison.Ordinal)).Select(static output => output.Path!)));
        OutputBody picture = read.Outputs[2];
        Assert.Equal((40, 30, "image/png"), (picture.Width, picture.Height, picture.MediaType));
        Assert.NotNull(picture.Digest);
        Assert.All(read.Outputs, static output => Assert.Null(output.Svg));
        OutputsBody drawing = await again.CallAsync<OutputsReadBody, OutputsBody>(OutputMethods.Read, new OutputsReadBody(session, read.Outputs[1].Id));
        Assert.StartsWith("<svg", drawing.Outputs[1].Svg, StringComparison.Ordinal);
        Assert.EndsWith("</svg>", drawing.Outputs[1].Svg, StringComparison.Ordinal);
        Assert.Null(drawing.Outputs[0].Svg);
        Assert.True(File.Exists(Path.Combine(root, "notes.txt")));
        await again.DisposeAsync();
    }

    [Fact]
    public async Task A_page_opens_as_itself_another_file_as_numbered_text_and_a_stranger_or_a_gone_file_is_refused()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient pane = await bench.ConnectAsync();
        _ = await pane.AttachPreviewAsync();
        pane.OnPreview = static asked => new PreviewAnswerBody(asked.RequestId, Text: "Opened.", Origin: asked.Origin);
        (TestClient owner, string root, Ag1.Domain.Ids.SessionId session) = await MakeAsync(bench);

        OutputOpenResultBody page = await owner.CallAsync<OutputOpenBody, OutputOpenResultBody>(OutputMethods.Open, new OutputOpenBody(session, "page.html"));
        OutputOpenResultBody text = await owner.CallAsync<OutputOpenBody, OutputOpenResultBody>(OutputMethods.Open, new OutputOpenBody(session, "a.txt"));
        OutputOpenResultBody outside = await owner.CallAsync<OutputOpenBody, OutputOpenResultBody>(OutputMethods.Open, new OutputOpenBody(session, "../secret.txt"));
        OutputOpenResultBody onlyRead = await owner.CallAsync<OutputOpenBody, OutputOpenResultBody>(OutputMethods.Open, new OutputOpenBody(session, "notes.txt"));
        File.Delete(Path.Combine(root, "a.txt"));
        OutputOpenResultBody gone = await owner.CallAsync<OutputOpenBody, OutputOpenResultBody>(OutputMethods.Open, new OutputOpenBody(session, "a.txt"));

        Assert.Equal(new OutputOpenResultBody(true), page);
        Assert.Equal(new OutputOpenResultBody(true), text);
        Assert.Equal(new OutputOpenResultBody(false, "Only a file this chat made or changed, inside its folder, opens here."), outside);
        Assert.Equal(outside, onlyRead);
        Assert.Equal(new OutputOpenResultBody(false, "This file is no longer in the chat's folder."), gone);
        PreviewRequestBody[] asked = [.. pane.EventsOf<PreviewRequestBody>(PreviewMethods.Requested)];
        Assert.Equal(2, asked.Length);
        Assert.Equal((PreviewActions.Open, "page.html"), (asked[0].Action, asked[0].Name));
        Assert.EndsWith("/page.html", asked[0].Location, StringComparison.Ordinal);
        Assert.EndsWith("/.ag1s/text/a.txt", asked[1].Location, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_text_file_is_served_as_escaped_numbered_lines_under_a_policy_that_runs_nothing()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient pane = await bench.ConnectAsync();
        _ = await pane.AttachPreviewAsync();
        pane.OnPreview = static asked => new PreviewAnswerBody(asked.RequestId, Text: "Opened.", Origin: asked.Origin);
        (TestClient owner, _, Ag1.Domain.Ids.SessionId session) = await MakeAsync(bench);
        _ = await owner.CallAsync<OutputOpenBody, OutputOpenResultBody>(OutputMethods.Open, new OutputOpenBody(session, "a.txt"));
        PreviewRequestBody asked = Assert.Single(pane.EventsOf<PreviewRequestBody>(PreviewMethods.Requested));

        string reply = await GetAsync(new Uri(asked.Location!), asked.Key);

        Assert.StartsWith("HTTP/1.1 200 ", reply, StringComparison.Ordinal);
        Assert.Contains("Content-Security-Policy: default-src 'none'; style-src 'unsafe-inline'", reply, StringComparison.Ordinal);
        Assert.Contains("<td class=\"n\">1</td><td class=\"l\">three &lt;b&gt;</td>", reply, StringComparison.Ordinal);
        Assert.Contains("<td class=\"n\">2</td><td class=\"l\">end</td>", reply, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>", reply, StringComparison.Ordinal);
    }

    /// <summary>A session that wrote a.txt three times, read notes.txt, wrote page.html, and answered with a picture and two drawings.</summary>
    private static async Task<(TestClient Owner, string Root, Ag1.Domain.Ids.SessionId Session)> MakeAsync(HostBench bench)
    {
        string root = bench.NewDirectory();
        Directory.CreateDirectory(Path.Combine(root, "out"));
        await File.WriteAllBytesAsync(Path.Combine(root, "out", "chart.png"), await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 40, 30), Ct);
        await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "read only", Ct);
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("c1", "write", """{"path":"a.txt","content":"one","expectedSha256":"absent"}""")),
            ModelScript.Call(("c2", "write", """{"path":"a.txt","content":"two"}""")),
            ModelScript.Call(("c3", "write", """{"path":"a.txt","content":"three <b>\nend\n"}""")),
            ModelScript.Call(("c4", "read", """{"path":"notes.txt"}""")),
            ModelScript.Call(("c5", "write", """{"path":"page.html","content":"<title>Page</title>","expectedSha256":"absent"}""")),
            ModelScript.Say(Answer)));
        _ = await owner.PromptAsync(session.SessionId, "Make them.").WaitAsync(Bound, Ct);
        Assert.Equal("three <b>\nend\n", await File.ReadAllTextAsync(Path.Combine(root, "a.txt"), Ct));
        return (owner, root, session.SessionId);
    }

    private static async Task<string> GetAsync(Uri address, string? key)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, address.Port, Ct);
        NetworkStream stream = client.GetStream();
        string head = string.Create(CultureInfo.InvariantCulture, $"GET {address.PathAndQuery} HTTP/1.1\r\nHost: 127.0.0.1:{address.Port}\r\n")
            + (key is null ? string.Empty : $"{PreviewMethods.KeyHeader}: {key}\r\n") + "\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), Ct);
        using var read = new MemoryStream();
        await stream.CopyToAsync(read, Ct);
        return Encoding.UTF8.GetString(read.ToArray());
    }
}
