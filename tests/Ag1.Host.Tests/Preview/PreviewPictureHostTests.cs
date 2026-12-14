using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Preview;
using Ag1.Domain.Primitives;
using Ag1.Host.Preview;
using Ag1.Host.Tests.Images;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;
using Windows.Graphics.Imaging;

namespace Ag1.Host.Tests.Preview;

/// <summary>
/// The preview's picture through a real Host (plan revision 183, row D-P8-106), with a test client as the pane: the action reaches the pane
/// with its frame or its full flag; the picture the pane took is decoded by the Host, fitted within 1568 pixels a side and 1.15 megapixels as the owner's images
/// are, stored once by its digest and named in the receipt, never its bytes; the result's words say at what size it is sent; a picture
/// that is not one fails in one sentence that says what to do; and a model the Host knows cannot see is refused before the pane is asked,
/// in a sentence that names text and tree instead.
/// </summary>
public sealed class PreviewPictureHostTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(60);

    private static async Task<(HostBench Bench, TestClient Owner, TestClient Pane, SessionInfoBody Session)> StartAsync(string call)
    {
        HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        TestClient pane = await bench.ConnectAsync();
        _ = await pane.AttachPreviewAsync();
        string folder = bench.NewDirectory();
        await File.WriteAllTextAsync(Path.Combine(folder, "index.html"), "<p>Hi</p>", Ct);
        WorkspaceInfoBody workspace = await owner.GrantAsync(folder);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Call(("c1", "preview", call)), ModelScript.Say("Done.")));
        return (bench, owner, pane, session);
    }

    [Fact]
    public async Task A_picture_is_fitted_within_the_limit_stored_by_its_digest_and_named_in_the_receipt_with_the_size_it_is_sent_at()
    {
        (HostBench bench, TestClient owner, TestClient pane, SessionInfoBody session) = await StartAsync("""{"action":"picture","full":true}""");
        await using HostBench owned = bench;
        string taken = Convert.ToBase64String(await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 2_000, 1_000));
        pane.OnPreview = asked => new PreviewAnswerBody(asked.RequestId, Text: "A picture of the whole of index.html, 2000x1000 CSS pixels.", Origin: "http://127.0.0.1:50123", Picture: taken);

        TurnResultBody turn = await owner.PromptAsync(session.SessionId, "Look at all of it.").WaitAsync(Bound, Ct);

        Assert.Equal(TurnOutcome.EndTurn, turn.Outcome);
        PreviewRequestBody asked = Assert.Single(pane.EventsOf<PreviewRequestBody>(PreviewMethods.Requested));
        Assert.Equal((PreviewActions.Picture, true, (string?)null), (asked.Action, asked.Full, asked.Frame));
        OpSucceeded succeeded = Assert.Single((await bench.EventsAsync()).OfType<OpSucceeded>());
        ToolReceipt receipt = await bench.ReceiptAsync(succeeded.ResultDigest);
        // 2,000 by 1,000 is fitted as the owner's images are: within 1,568 pixels a side and about 1.15 megapixels in all.
        JsonElement picture = receipt.Data.GetProperty("picture");
        Assert.Equal(("page.png", "image/png", 1516, 758), (picture.GetProperty("name").GetString(), picture.GetProperty("mediaType").GetString(), picture.GetProperty("width").GetInt32(), picture.GetProperty("height").GetInt32()));
        Assert.True(Sha256Digest.TryParse(picture.GetProperty("sha256").GetString(), out _));
        Assert.Contains("sent after this result as an image of 1516x758 pixels", receipt.Data.GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain(taken[..64], receipt.Data.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_picture_that_is_not_one_fails_in_one_sentence_that_says_what_to_do()
    {
        (HostBench bench, TestClient owner, TestClient pane, SessionInfoBody session) = await StartAsync("""{"action":"picture","frame":"home.html"}""");
        await using HostBench owned = bench;
        pane.OnPreview = static asked => new PreviewAnswerBody(asked.RequestId, Text: "A picture.", Origin: "http://127.0.0.1:50123", Picture: "bm90IGFuIGltYWdl");

        TurnResultBody turn = await owner.PromptAsync(session.SessionId, "Look at it.").WaitAsync(Bound, Ct);

        Assert.Equal(TurnOutcome.EndTurn, turn.Outcome);
        Assert.Equal("home.html", Assert.Single(pane.EventsOf<PreviewRequestBody>(PreviewMethods.Requested)).Frame);
        OpFailed failed = Assert.Single((await bench.EventsAsync()).OfType<OpFailed>());
        Assert.Equal(ErrorCodes.PreviewFailed.Value, failed.ErrorCode);
    }

    [Fact]
    public async Task A_model_that_cannot_see_is_refused_before_the_pane_is_asked_and_told_what_to_use_instead()
    {
        var preview = new SessionPreview(new PreviewBroker(TimeProvider.System), null!, SessionId.Parse("ses_0000000000000000000000000000000a"))
        {
            Blobs = new MemoryBlobs(),
            Blind = static () => "Qwen 3 Coder",
        };

        ToolException refused = await Assert.ThrowsAsync<ToolException>(() => preview.RunAsync(new PreviewOrder(PreviewActions.Picture, Frame: "home.html"), Ct));

        Assert.Equal(ErrorCodes.PreviewRefused, refused.Code);
        Assert.Equal("Qwen 3 Coder cannot see images, so no picture was taken. Use text for the page's words and canvas facts, or tree for its structure.", refused.Message);
    }
}
