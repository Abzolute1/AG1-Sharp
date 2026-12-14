using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Preview;
using Ag1.Domain.Primitives;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Context.Compiler;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Preview;

/// <summary>
/// The preview's picture in the Kernel (plan revision 183, row D-P8-106): a picture the pane took rides with its result as an image named
/// by its digest, its words enveloped as the page's are; its result always has an artifact, so the context can set the picture aside like
/// any large result, and the stub says it was set aside and how to see the page again; the result read back from the journal after a
/// restart is the very message the model was shown; and a picture is charged by the wire's estimate.
/// </summary>
public sealed class PreviewPictureTests
{
    private const string Origin = "http://127.0.0.1:50123";
    private static readonly Sha256Digest Digest = Sha256Digest.Compute([1, 2, 3]);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static PreviewAnswer Taken(PreviewOrder order) => new("A picture of the frame home.html at its own size, 1280x800 CSS pixels.", Origin, [])
    {
        Picture = string.Equals(order.Action, PreviewActions.Picture, StringComparison.Ordinal) ? new PreviewPicture("home.html.png", "image/png", Digest, 1280, 800) : null,
    };

    [Fact]
    public async Task A_picture_rides_with_its_result_by_digest_its_result_has_an_artifact_and_reads_back_the_same_after_a_restart()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "preview", """{"action":"picture","frame":"home.html"}""")), ModelScript.Say("Done."), ModelScript.Say("Again."));
        var preview = new ScriptedPreview { Answer = Taken };
        bench.Preview = preview;
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("look at the home mockup", Ct);

        Assert.Equal(new PreviewOrder("picture", Frame: "home.html"), Assert.Single(preview.Orders));
        ToolResultMessage shown = Assert.Single(bench.Model.Requests[1].ToolResults());
        Assert.False(shown.IsError);
        Assert.StartsWith("<untrusted source=\"tool:preview\"", shown.Content, StringComparison.Ordinal);
        Assert.Contains("home.html at its own size", shown.Content, StringComparison.Ordinal);
        ImagePart image = Assert.Single(shown.Images!);
        Assert.Equal(("home.html.png", "image/png", Digest, 1280, 800), (image.Name, image.MediaType, image.Digest, image.Width, image.Height));
        Assert.True(image.Bytes().IsEmpty);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Contains(events.OfType<ArtifactRecorded>(), static artifact => artifact.Kind == ArtifactKind.Result && string.Equals(artifact.Tool, "preview", StringComparison.Ordinal));

        SessionId id = session.SessionId;
        await bench.CrashAndRestartAsync();
        SessionActor reopened = await bench.OpenSessionAsync(id);
        _ = await reopened.PromptAsync("and again", Ct);

        ToolResultMessage read = Assert.Single(bench.Model.Requests[^1].ToolResults());
        Assert.Equal(shown.Content, read.Content);
        Assert.Equal(image, Assert.Single(read.Images!));
    }

    [Fact]
    public async Task A_full_page_picture_is_asked_with_full_and_a_full_with_a_frame_never_reaches_the_pane()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "preview", """{"action":"picture","full":true}"""), ("c2", "preview", """{"action":"picture","frame":"home.html","full":true}""")),
            ModelScript.Say("Done."));
        var preview = new ScriptedPreview { Answer = Taken };
        bench.Preview = preview;
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("look at the whole page", Ct);

        Assert.Equal(new PreviewOrder("picture", Full: true), Assert.Single(preview.Orders));
        ToolResultMessage refused = bench.Model.Requests[1].ToolResults()[1];
        Assert.True(refused.IsError);
        Assert.Contains("only picture of a page takes full", refused.Content, StringComparison.Ordinal);
        Assert.Contains("picture", bench.Model.Requests[0].Tools.Single(static tool => string.Equals(tool.Name, "preview", StringComparison.Ordinal)).InputSchema.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public void An_old_picture_is_set_aside_with_its_words_and_the_stub_says_how_to_see_the_page_again()
    {
        var picture = new ImagePart("home.html.png", "image/png", Digest, 1280, 800);
        const string Words = "A picture of the frame home.html.";
        ResultItem plain = Branches.Result(2, "c1", "preview", Words, new StubSource("art_r2", "preview", Words, Words.Length, "9f86d081884c7d659a2feae0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08"));
        ResultItem withPicture = plain with { Message = plain.Message with { Images = [picture] } };

        var stub = (ToolResultMessage)Projector.Reduce(withPicture, Rung.ResultStub, Branches.Boundary)!;

        Assert.Same(withPicture.Message, Projector.Reduce(withPicture, Rung.Verbatim, Branches.Boundary));
        Assert.Null(stub.Images);
        Assert.Contains(Projector.PictureSetAside(1).TrimEnd(), stub.Content, StringComparison.Ordinal);
        Assert.Equal(ContextCompiler.ResultStubBytes, ContextCompiler.Bytes(withPicture));
        Assert.Equal(Words.Length, ContextCompiler.Bytes(plain));
    }

    [Fact]
    public void Under_pressure_the_older_pictures_are_set_aside_and_the_newest_stays_in_view()
    {
        var picture = new ImagePart("home.html.png", "image/png", Digest, 1280, 800);
        var branch = new Branches().User("Check the mockups.");
        for (int round = 0; round < 12; round++)
        {
            branch.Round("preview", 60);
        }

        branch.Say("Done.");
        BranchItem[] items = [.. branch.Items.Select(item => item is ResultItem result ? result with { Message = result.Message with { Images = [picture] } } : item)];

        CompileResult result = ContextCompiler.Compile(items, new Dictionary<long, Rung>(), Branches.Options(window: 16_000));

        ToolResultMessage[] results = [.. result.Projection.OfType<ToolResultMessage>()];
        Assert.Contains(results, static message => message.Images is null && message.Content.Contains("picture this result carried was set aside", StringComparison.Ordinal));
        Assert.NotNull(results[^1].Images);
        Assert.True(result.Stats.InView <= Branches.Budget(16_000).Target);
    }

    [Fact]
    public void A_picture_is_charged_by_the_wires_estimate()
    {
        var picture = new ImagePart("home.html.png", "image/png", Digest, 1280, 800);
        var plain = new ToolResultMessage("c1", "words", IsError: false);
        var shown = plain with { Images = [picture] };
        ContextBudget budget = Branches.Budget(200_000);
        var item = Branches.Result(2, "c1", "preview", "words", stored: null);
        WireCounter anthropic = WireCounter.For(ProviderProfile.AnthropicDefault);

        int extra = anthropic.Tokens(item, shown, null, budget) - anthropic.Tokens(item, plain, null, budget);

        Assert.InRange(extra, ImageCost.Tokens(ImageWire.Anthropic, picture) - 2, ImageCost.Tokens(ImageWire.Anthropic, picture) + 2);
        Assert.True(Projected.UnitsOf(shown) > Projected.UnitsOf(plain));
    }
}
