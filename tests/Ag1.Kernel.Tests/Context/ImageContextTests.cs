using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing;
using Ag1.Tools.Catalog;

namespace Ag1.Kernel.Tests.Context;

/// <summary>
/// Images a user attached (images of 2026-12-04, D-P8-75), as the Kernel takes them: the trailing image lines the Host placed in the
/// prompt become the message's images by reference, its words keep nothing of them, and the stored message names each blob and never
/// holds its bytes. An image costs its wire's published estimate, neither nothing nor its byte count.
/// </summary>
public sealed class ImageContextTests
{
    private static readonly byte[] BoundaryKey = [.. Enumerable.Range(1, 32).Select(static value => (byte)value)];

    private static readonly Sha256Digest Sent = Sha256Digest.Compute([1, 2, 3]);

    private static readonly Sha256Digest Original = Sha256Digest.Compute([4, 5, 6]);

    private static string Line(int width = 1000, int height = 1000) =>
        AttachedImageBlocks.Line(new ImagePart("shot.png", "image/png", Sent, width, height), Original);

    private static ContextAssembler Assembler(out SessionRecord record)
    {
        record = new SessionRecord(new SessionId(1));
        return new ContextAssembler(record, ToolCatalog.CreateDefault(), new SequentialIdSource(), new KernelOptions(BoundaryKey) { Context = new CompilerOptions(200_000) }, cold: false);
    }

    [Fact]
    public void The_trailing_image_lines_of_a_prompt_become_its_images_and_leave_its_words()
    {
        ContextAssembler assembler = Assembler(out SessionRecord record);
        assembler.Record(record, new TurnId(1));
        assembler.AddPrompt("What is this?\n\n" + Line() + "\n" + Line(640, 480));
        PendingRecords pending = assembler.TakeUnrecorded(new TurnId(1));
        assembler.Record(record, new TurnId(1));

        CompiledContext compiled = assembler.Compile(new ContextTail(SessionMode.Interactive, Tainted: false, []), 8_192, ModelEffort.Medium, new TurnId(1), 1);

        UserMessage user = Assert.IsType<UserMessage>(compiled.Request.Messages[0]);
        Assert.Equal("What is this?", user.Text);
        Assert.Equal([(1000, 1000), (640, 480)], user.Images!.Select(static image => (image.Width, image.Height)));
        Assert.All(user.Images!, static image => Assert.Equal(Sent, image.Digest));
        Assert.All(user.Images!, static image => Assert.True(image.Bytes().IsEmpty));
        string stored = System.Text.Encoding.UTF8.GetString(ModelCodec.EncodeMessage(user));
        Assert.Contains(Sent.ToString(), stored, StringComparison.Ordinal);
        Assert.DoesNotContain("attached-image", stored, StringComparison.Ordinal);
        Assert.NotNull(pending);
    }

    [Fact]
    public void An_image_line_the_user_typed_among_their_words_is_not_an_image()
    {
        (string text, IReadOnlyList<AttachedImage> images) = AttachedImageBlocks.Split(Line() + "\nWhat does this line mean?");

        Assert.Empty(images);
        Assert.StartsWith(AttachedImageBlocks.Opening, text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_line_that_states_a_size_larger_than_is_sent_or_another_kind_is_not_an_image()
    {
        string tooWide = Line().Replace("width=\"1000\"", "width=\"5000\"", StringComparison.Ordinal);
        string gif = Line().Replace("image/png", "image/gif", StringComparison.Ordinal);

        Assert.Empty(AttachedImageBlocks.Split("Look\n\n" + tooWide).Images);
        Assert.Empty(AttachedImageBlocks.Split("Look\n\n" + gif).Images);
    }

    [Theory]
    [InlineData(ProviderProtocol.Anthropic, false, 1334)]
    [InlineData(ProviderProtocol.OpenAiResponses, false, 765)]
    [InlineData(ProviderProtocol.OpenAiCompat, false, 765)]
    [InlineData(ProviderProtocol.Gemini, false, 1032)]
    [InlineData(ProviderProtocol.OpenAiCompat, true, 1298)]
    public void An_image_costs_its_wires_published_estimate(ProviderProtocol protocol, bool local, int imageTokens)
    {
        var profile = new ProviderProfile("p", protocol, new Uri(local ? "http://127.0.0.1:8080" : "https://example.com"), "m", 200_000, 8_000, Local: local);
        var plain = new UserMessage("What is this?");
        var seen = new UserMessage("What is this?", [new ImagePart("shot.png", "image/png", Sent, 1000, 1000)]);
        ContextBudget budget = ContextBudget.From(new CompilerOptions(200_000));
        WireCounter counter = WireCounter.For(profile);

        int difference = counter.Tokens(new UserItem(1, seen), seen, null, budget) - counter.Tokens(new UserItem(1, plain), plain, null, budget);

        Assert.Equal(imageTokens, ImageCost.Tokens(ImageCost.WireOf(profile), 1000, 1000));
        Assert.InRange(difference, imageTokens, imageTokens + 1);
        Assert.True(difference < 4 * 1000 * 1000 / ContextBudget.UnitsPerToken, "an image is never counted as its pixels or its bytes");
    }

    [Fact]
    public void A_compiled_request_with_an_image_reports_more_in_view_than_the_same_words_alone()
    {
        ContextAssembler plain = Assembler(out SessionRecord plainRecord);
        plain.AddPrompt("What is this?");
        plain.Record(plainRecord, new TurnId(1));
        ContextAssembler seen = Assembler(out SessionRecord seenRecord);
        seen.AddPrompt("What is this?\n\n" + Line());
        seen.Record(seenRecord, new TurnId(1));
        var tail = new ContextTail(SessionMode.Interactive, Tainted: false, []);

        long without = plain.Compile(tail, 8_192, ModelEffort.Medium, new TurnId(1), 1).Result!.Stats.InView;
        long with = seen.Compile(tail, 8_192, ModelEffort.Medium, new TurnId(1), 1).Result!.Stats.InView;

        // The options name the local profile when none is chosen, so the local projector's rule applies.
        int expected = ImageCost.Tokens(ImageCost.WireOf(new KernelOptions(BoundaryKey).Provider), 1000, 1000);
        Assert.Equal(1298, expected);
        Assert.InRange(with - without, expected, expected + 2);
    }

    [Fact]
    public void Images_are_fitted_within_the_limits_keeping_their_shape()
    {
        Assert.Equal((800, 600), ImageLimits.Fitted(800, 600));
        (int width, int height) = ImageLimits.Fitted(4000, 3000);
        Assert.True(width <= ImageLimits.MaxSide && height <= ImageLimits.MaxSide && (long)width * height <= ImageLimits.MaxPixels);
        Assert.InRange((double)width / height, 1.32, 1.34);
        (int tallWidth, int tallHeight) = ImageLimits.Fitted(1000, 20_000);
        Assert.Equal(ImageLimits.MaxSide, tallHeight);
        Assert.Equal(78, tallWidth);
    }
}
