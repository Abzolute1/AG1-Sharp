using Ag1.Domain.Providers;

namespace Ag1.Desktop.Tests.Conversation;

public sealed class ImageIntentTests
{
    [Theory]
    [InlineData("Create an image of a cow with cloud wings")]
    [InlineData("Please draw me a fox in the snow.")]
    [InlineData("Could you please make a photorealistic portrait of a dog?")]
    [InlineData("Generate a cinematic black and white picture of a lighthouse.")]
    [InlineData("I’d like you to draw a map of the world.")]
    [InlineData("I need an illustration for this chapter")]
    [InlineData("Kan du lage et bilde av en ku med vinger av skyer?")]
    [InlineData("Generer et bilde av fjorden")]
    [InlineData("Dibuja una vaca")]
    [InlineData("Make me a new image of a bike, without text")]
    [InlineData("Crée une image d’un phare")]
    public void Explicit_requests_require_images_even_after_another_result(string words)
    {
        Assert.Equal(ImagePurpose.Create, ImageIntent.Read(words));
        Assert.Equal(ImagePurpose.Create, ImageIntent.Read(words, hasSource: true));
    }

    [Theory]
    [InlineData("Write a prompt to generate an image of a cow with cloud wings")]
    [InlineData("Please don't generate a picture of a dog")]
    [InlineData("Do not draw a duck")]
    [InlineData("Do not actually generate an image, just describe it")]
    [InlineData("How do I generate an image?")]
    [InlineData("Create an image generation endpoint")]
    [InlineData("Create a Docker image for this repo")]
    [InlineData("If I asked you to create an image, what would happen?")]
    [InlineData("Can you explain how image generation works?")]
    [InlineData("Create an SVG image of a lighthouse in code")]
    [InlineData("Generate an image prompt for a portrait")]
    [InlineData("Describe the attached photo")]
    [InlineData("Analyze this image for errors")]
    [InlineData("Skriv en prompt for å lage et bilde")]
    [InlineData("Create an image of a cow – text only")]
    [InlineData("/plan generate a picture")]
    [InlineData("> draw a picture")]
    [InlineData("“Make a picture of a dog”")]
    [InlineData("What would the image look like?")]
    [InlineData("Tell me how to edit this image")]
    public void Do_not_offer_an_image_for_discussion_code_or_a_quoted_example(string message)
    {
        Assert.Equal(ImagePurpose.Text, ImageIntent.Read(message));
        Assert.Equal(ImagePurpose.Text, ImageIntent.Read(message, hasSource: true));
    }

    [Theory]
    [InlineData("Make it a little warmer")]
    [InlineData("Now add cloud wings")]
    [InlineData("Give the cow bigger wings")]
    [InlineData("Remove the shadow and keep the tree")]
    [InlineData("Endre bakgrunnen til grønn")]
    public void A_change_needs_a_picture_from_this_chat(string message)
    {
        Assert.NotEqual(ImagePurpose.Create, ImageIntent.Read(message));
        Assert.Equal(ImagePurpose.Edit, ImageIntent.Read(message, hasSource: true));
    }

    [Fact]
    public void Uncertain_visual_requests_belong_to_the_model_and_never_force_a_tool()
    {
        Assert.Equal(ImagePurpose.AskModel, ImageIntent.Read("A watercolour landscape of my home would be nice"));
        Assert.Equal(ImagePurpose.AskModel, ImageIntent.Read("生成一张有翅膀的牛的图片"));
        Assert.Equal(ImagePurpose.Text, ImageIntent.Read("Run the tests"));
        Assert.Equal(ImagePurpose.Text, ImageIntent.Read(new string(' ', 20000)));
    }
}
