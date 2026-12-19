using Ag1.Domain.Providers;

namespace Ag1.Desktop.Tests.Conversation;

public sealed class ImageIntentTests
{
    [Theory]
    [InlineData("Create an image of a cow with cloud wings")]
    [InlineData("Hey, could you please make an image of a cow with cloud wings?")]
    [InlineData("A picture of a cow with cloud wings")]
    [InlineData("Generate a painting of a python curled around a tree")]
    [InlineData("Make an image of a cow with cloud wings without any text")]
    [InlineData("Gi meg et bilde av en ku med vinger av skyer")]
    [InlineData("Et bilde av en ku med vinger av skyer")]
    [InlineData("生成一张有翅膀的牛的图片")]
    [InlineData("Make me a picture of a cow with cloud wings")]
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
    [InlineData("Just make image requests through multimodels foolproof")]
    [InlineData("Make the image picker easier to use")]
    [InlineData("Do not draw a duck")]
    [InlineData("Draw a conclusion from my last three commits")]
    [InlineData("Add a button to the app")]
    [InlineData("Can you generate images?")]
    [InlineData("Run the tests")]
    [InlineData("Change the settings page")]
    [InlineData("Create an image of a cow. Actually don't do it")]
    [InlineData("Create a website with a hero image of a cow")]
    [InlineData("Can you describe a cow with cloud wings?")]
    [InlineData("How do I draw a cow?")]
    [InlineData("Make an illustration in Python")]
    [InlineData("Create an image of a cow but just describe it for now")]
    [InlineData("Change my password")]
    [InlineData("Add this to my shopping list")]
    [InlineData("Remove the background task")]
    [InlineData("Make it a calendar reminder")]
    [InlineData("Thanks!")]
    [InlineData("No images please")]
    [InlineData("No, don't make their arm robotic")]
    [InlineData("No, can you describe their arm?")]
    [InlineData("No, just explain how an edit works")]
    [InlineData("Don't make their arm robotic, just explain it")]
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
    [InlineData("Give it cloud wings")]
    [InlineData("Make the wings a brighter blue")]
    [InlineData("Make the background transparent")]
    [InlineData("Now make it blue")]
    [InlineData("Make me have a flanell outfit, preserve my face and all other features")]
    [InlineData("Make me have a flannel outfit and keep my face the same")]
    [InlineData("Can you put me in a flannel shirt? Keep my face exactly the same.")]
    [InlineData("Dress me in a blue jacket")]
    [InlineData("Put me in a red sweater without changing my face")]
    [InlineData("Change my clothes to a flannel outfit")]
    [InlineData("Make this photo look like a painting")]
    [InlineData("No, make their arm robotic")]
    [InlineData("no make their arm robotic")]
    [InlineData("no I mean make their arm robotic")]
    [InlineData("make his arm robotic")]
    [InlineData("Make her arm robotic. Keep the rest of the image as it is.")]
    [InlineData("No, make their arm robotic.")]
    [InlineData("NO! Make his arm robotic, keep the rest unchanged")]
    [InlineData("Actually, turn her right arm into a robotic one")]
    [InlineData("No, make the left arm robotic")]
    [InlineData("No, give it cloud wings instead")]
    [InlineData("Nei, gjør armen robotisk")]
    [InlineData("Not quite. Make their arm mechanical instead")]
    [InlineData("Make it blue without changing the background")]
    [InlineData("Sharpen the wings")]
    [InlineData("Now adjust the color of the clouds")]
    [InlineData("A little brighter, please")]
    [InlineData("Add a sunset behind the cow")]
    public void A_change_needs_a_picture_from_this_chat(string message)
    {
        Assert.NotEqual(ImagePurpose.Create, ImageIntent.Read(message));
        Assert.Equal(ImagePurpose.Edit, ImageIntent.Read(message, hasSource: true));
    }

    [Theory]
    [InlineData("No, make their arm robotic")]
    [InlineData("no make their arm robotic")]
    [InlineData("Make me have a flanell outfit, preserve my face and all other features")]
    public void An_explicit_personal_edit_still_needs_a_picture_after_a_switch_to_an_empty_chat(string message) =>
        Assert.Equal(ImagePurpose.Edit, ImageIntent.Read(message));

    [Fact]
    public void Uncertain_visual_requests_belong_to_the_model_and_never_force_a_tool()
    {
        Assert.Equal(ImagePurpose.AskModel, ImageIntent.Read("A watercolour landscape of my home would be nice"));
        Assert.Equal(ImagePurpose.AskModel, ImageIntent.Read("Could you make me a cow with cloud wings?"));
        Assert.Equal(ImagePurpose.Text, ImageIntent.Read("Run the tests"));
        Assert.Equal(ImagePurpose.Text, ImageIntent.Read(new string(' ', 20000)));
    }
}
