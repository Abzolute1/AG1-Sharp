using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// Images in the composer and the transcript (images of 2026-12-04, D-P8-75): an image is attached from anywhere up to the Host's
/// limits, each refusal one sentence; a model the Host says cannot see holds the message in one sentence until the images are removed
/// or the model changes; the transcript shows a message's images in boxes whose size is known from the message before any pixel is
/// read, and a read the Host refuses is no image rather than an error. Paths and names are test data.
/// </summary>
public sealed class ImageAttachmentTests
{
    private const string Folder = @"C:\Users\Owner\notes";
    private static readonly SessionId Session = SessionId.Parse("ses_0000000000000000000000000000000d");

    [Fact]
    public void An_image_is_taken_from_anywhere_up_to_the_Hosts_limits_and_each_refusal_is_one_sentence()
    {
        var attached = new Attachments();

        attached.Add([(@"D:\Shots\screen.png", 2_000_000, false, true), (@"D:\Shots\huge.png", ImageLimits.MaxSourceBytes + 1, false, true)], Folder, chat: false);

        AttachedFile image = Assert.Single(attached.Items);
        Assert.Equal((true, @"D:\Shots\screen.png", "Image screen.png"), (image.IsImage, image.Sent, image.AccessibleName));
        Assert.Equal("huge.png is larger than 20 MB, the most an attached image may be.", attached.Problem);

        attached.Add([.. Enumerable.Range(1, 8).Select(static n => (@"D:\Shots\more" + n + ".png", 10L, false, true))], Folder, chat: false);
        Assert.Equal(ImageLimits.MaxPerMessage, attached.Items.Count(static item => item.IsImage));
        Assert.Equal("A message takes at most 8 images, so 1 was left out.", attached.Problem);
    }

    [Fact]
    public void A_model_that_cannot_see_holds_the_message_in_one_sentence_until_the_images_go_or_the_model_changes()
    {
        var attached = new Attachments { Blind = "Local 7B" };
        attached.Add([(Folder + @"\NOTES.md", 10, true, false)], Folder, chat: false);
        Assert.Equal((true, string.Empty), (attached.CanSend, attached.Problem));

        attached.Add([(@"D:\Shots\screen.png", 10, false, true)], Folder, chat: false);
        Assert.Equal((false, "Local 7B cannot see images. Remove them, or choose a model that can."), (attached.CanSend, attached.Problem));

        attached.Blind = null;
        Assert.Equal((true, string.Empty), (attached.CanSend, attached.Problem));

        attached.Blind = "Local 7B";
        Assert.False(attached.CanSend);
        attached.Remove(attached.Items.Single(static item => item.IsImage));
        Assert.Equal((true, string.Empty, 1), (attached.CanSend, attached.Problem, attached.Items.Count));
    }

    [Fact]
    public void A_messages_images_are_boxed_by_their_stated_size_before_any_pixel_is_read_and_not_shown_as_words()
    {
        var sent = new ImagePart("wide.png", "image/png", Sha256Digest.Compute([1]), 1000, 250);
        var small = new ImagePart("tiny.jpg", "image/jpeg", Sha256Digest.Compute([2]), 40, 30);
        string prompt = "Look at these.\n\n" + AttachedImageBlocks.Line(sent, Sha256Digest.Compute([3])) + "\n" + AttachedImageBlocks.Line(small, Sha256Digest.Compute([4]));
        var block = new PromptBlock("trn_0000000000000000000000000000000d");

        block.Show(prompt, cut: false);

        Assert.Equal("Look at these.", block.Text);
        Assert.Equal(["wide.png", "tiny.jpg"], block.Images.Select(static image => image.Name), StringComparer.Ordinal);
        Assert.Equal((200d, 50d), block.Images[0].Thumbnail);
        Assert.Equal((40d, 30d), block.Images[1].Thumbnail);
        Assert.Equal("Image wide.png, 1000 by 250 pixels", block.Images[0].AccessibleName);
        IReadOnlyList<ShownImage> first = block.Images;
        block.Show(prompt, cut: false);
        Assert.Same(first, block.Images);
    }

    [Fact]
    public void A_box_is_scaled_down_never_up_and_keeps_its_shape()
    {
        Assert.Equal((200d, 100d), ShownImage.Fit(1600, 800, 200, 140));
        Assert.Equal((70d, 140d), ShownImage.Fit(500, 1000, 200, 140));
        Assert.Equal((12d, 9d), ShownImage.Fit(12, 9, 200, 140));
        Assert.Equal((1d, 1d), ShownImage.Fit(0, 0, 200, 140));
    }

    [Fact]
    public async Task An_image_is_read_from_the_Host_by_its_blob_and_a_read_it_refuses_is_no_image()
    {
        Sha256Digest digest = Sha256Digest.Compute([5]);
        ImageReadBody? asked = null;
        var reader = new ImageReader(
            (body, _) =>
            {
                asked = body;
                return Task.FromResult(new ImageReadResultBody(2, 1, Convert.ToBase64String(new byte[8]), "image/png"));
            },
            Session);
        var refusing = new ImageReader((_, _) => Task.FromException<ImageReadResultBody>(new HostCallException("entity_not_found", "gone")), Session);

        ImageReadResultBody? read = await new ShownImage("a.png", digest, 2, 1) { Reader = reader }.ReadAsync(400, withFile: false, TestContext.Current.CancellationToken);
        ImageReadResultBody? refused = await new ShownImage("a.png", digest, 2, 1) { Reader = refusing }.ReadAsync(400, withFile: true, TestContext.Current.CancellationToken);
        ImageReadResultBody? unreachable = await new ShownImage("a.png", digest, 2, 1).ReadAsync(400, withFile: false, TestContext.Current.CancellationToken);

        Assert.Equal(new ImageReadBody(Session, digest, 400, null), asked);
        Assert.Equal((2, 1), (read!.Width, read.Height));
        Assert.Null(refused);
        Assert.Null(unreachable);
    }

    [Fact]
    public void An_image_is_known_by_its_signature_and_a_pasted_bitmap_is_one()
    {
        byte[] bitmap = new byte[54];
        "BM"u8.CopyTo(bitmap);
        bitmap[14] = 40;
        byte[] webp = [.. "RIFF"u8, 0, 0, 0, 0, .. "WEBP"u8];

        Assert.Equal("image/png", ImageSignature.Of([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0]));
        Assert.Equal("image/jpeg", ImageSignature.Of([0xFF, 0xD8, 0xFF, 0xE0]));
        Assert.Equal("image/gif", ImageSignature.Of("GIF89a"u8));
        Assert.Equal("image/webp", ImageSignature.Of(webp));
        Assert.Equal("image/bmp", ImageSignature.Of(bitmap));
        Assert.Null(ImageSignature.Of("BM is how this note starts"u8));
        Assert.Null(ImageSignature.Of("# Notes\n"u8));
    }
}
