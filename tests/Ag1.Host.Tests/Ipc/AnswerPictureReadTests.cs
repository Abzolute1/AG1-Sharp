using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Host.Tests.Images;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;
using Windows.Graphics.Imaging;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// The pictures an answer names, through a real Host (images out of 2026-12-05, row D-P8-110): the file in the session's folder is kept
/// when the answer is final, and <c>conversation.read</c> gives it with its answer after the file went and the Host started again, its
/// pixels read back by <c>image.read</c>; a file that is not there is the one sentence that says so.
/// </summary>
public sealed class AnswerPictureReadTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_picture_named_in_an_answer_is_read_back_with_it_after_its_file_went_and_the_Host_started_again()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        Directory.CreateDirectory(Path.Combine(root, "out"));
        await File.WriteAllBytesAsync(Path.Combine(root, "out", "chart.png"), await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 40, 30), Ct);
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("The chart: ![Sales](out/chart.png) and ![old](none.png)")));
        await owner.PromptAsync(session.SessionId, "Draw the chart.");
        await owner.DisposeAsync();

        await bench.RestartAsync(() => File.Delete(Path.Combine(root, "out", "chart.png")));
        TestClient again = await bench.ConnectAsync();
        ConversationBody read = await again.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, ConversationLimits.MaxTurns));

        ConversationAnswerBody answer = Assert.Single(Assert.Single(read.Turns).Answers);
        Assert.Equal("The chart: ![Sales](out/chart.png) and ![old](none.png)", answer.Text);
        Assert.NotNull(answer.Images);
        Assert.Equal(2, answer.Images.Count);
        ConversationImageBody chart = answer.Images[0];
        Assert.Equal(("out/chart.png", 40, 30, "image/png", null), (chart.Target, chart.Width, chart.Height, chart.MediaType, chart.Problem));
        Assert.Equal(new ConversationImageBody("none.png", Problem: AnswerPictureWords.Missing), answer.Images[1]);
        ImageReadResultBody pixels = await again.CallAsync<ImageReadBody, ImageReadResultBody>(ImageMethods.Read, new ImageReadBody(session.SessionId, chart.Digest!.Value, 100));
        Assert.Equal((40, 30), (pixels.Width, pixels.Height));
        Assert.Equal(40 * 30 * 4, Convert.FromBase64String(pixels.Pixels).Length);
        await again.DisposeAsync();
    }
}
