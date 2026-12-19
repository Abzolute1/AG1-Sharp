using Ag1.Desktop.Presentation.Design;
using Ag1.Testing.Manifest;

namespace Ag1.Desktop.Tests.Theme;

public sealed class ImagePreferencesTests : IDisposable
{
    private readonly string _root = TestManifest.CreateFolder("ag1s-image-prefs-");

    public void Dispose() => TestManifest.DeleteFolder(_root);

    [Fact]
    public void The_owner_can_connect_local_images_without_allowing_paid_requests()
    {
        string file = DisplayPreferences.FileIn(_root);
        DisplayPreferences settings = DisplayPreferences.Load(file);
        Assert.Null(settings.Images.ChatTool());
        settings.Images = new ImagePreferences(43210, LocalChat: true, LocalSize: 2);
        ImagePreferences saved = DisplayPreferences.Load(file).Images;
        Assert.Equal(settings.Images, saved);
        Assert.Equal((512, 768), saved.Size(cloud: false));
        Assert.Equal(43210, saved.ChatTool()!.LocalPort);
        Assert.Null(saved.ChatTool()!.OpenAiModel);
        settings.Images = saved with { LocalChat = false, Cloud = true, CloudModel = 1, CloudSize = 1 };
        saved = DisplayPreferences.Load(file).Images;
        Assert.Equal((1536, 1024), saved.Size(cloud: true));
        Assert.Null(saved.ChatTool()!.LocalPort);
        Assert.Equal("gpt-image-2.5-flare", saved.ChatTool()!.OpenAiModel);
        settings.Images = new ImagePreferences();
        Assert.DoesNotContain("images.", File.ReadAllText(file), StringComparison.Ordinal);
    }

    [Fact]
    public void A_malformed_preferences_file_cannot_silently_enable_paid_images_or_change_the_destination()
    {
        string file = DisplayPreferences.FileIn(_root);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "images.port=https://example.test\nimages.openai=true\nimages.openaiModel=another\nimages.localChat=Yes\nimages.localSize=-2\n");
        Assert.Equal(new ImagePreferences(), DisplayPreferences.Load(file).Images);
    }
}
