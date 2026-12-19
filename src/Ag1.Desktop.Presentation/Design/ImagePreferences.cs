using System.Globalization;
using Ag1.Contracts.Model;

namespace Ag1.Desktop.Presentation.Design;

/// <summary>Validated choices for the chat model's image tools and the standalone models in its picker.</summary>
/// <param name="Port">A WebUI-compatible server on this PC only.</param>
/// <param name="LocalChat">Allow the chat model to call this local renderer.</param>
/// <param name="LocalSize">The preferred local canvas.</param>
/// <param name="Cloud">The owner explicitly enabled the separately billed OpenAI Images API.</param>
/// <param name="CloudModel">One of the supported OpenAI image models.</param>
/// <param name="CloudSize">The preferred standalone OpenAI canvas.</param>
public sealed record ImagePreferences(int Port = 7860, bool LocalChat = false, int LocalSize = 0, bool Cloud = false, int CloudModel = 0, int CloudSize = 0)
{
    /// <summary>Stable model identifiers. A setting can select only a known identifier.</summary>
    public static IReadOnlyList<string> Models { get; } = ["gpt-image-2.5-sunburst", "gpt-image-2.5-flare", "gpt-image-2"];

    /// <summary>Selected OpenAI model for the owner's next authorized request.</summary>
    public string Model => Models[CloudModel is >= 0 and < 3 ? CloudModel : 0];

    /// <summary>Dimensions of a standalone request, restricted to the sizes accepted by the Host.</summary>
    public (int Width, int Height) Size(bool cloud) => cloud
        ? CloudSize switch { 1 => (1536, 1024), 2 => (1024, 1536), _ => (1024, 1024) }
        : LocalSize switch { 1 => (768, 512), 2 => (512, 768), 3 => (1024, 1024), _ => (512, 512) };

    /// <summary>Capabilities offered on a new user message. Reading settings never sends anything.</summary>
    public ImageTool? ChatTool()
    {
        (int width, int height) = Size(cloud: false);
        return LocalChat || Cloud ? new ImageTool(width, height, LocalChat ? Port : null, Cloud ? Model : null) : null;
    }

    /// <summary>The field is a port, never a URL, a key or an arbitrary command.</summary>
    public static bool TryPort(string? text, out int port) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is >= 1024 and <= 65535;

    internal ImagePreferences Read(string key, string value) => key switch
    {
        "images.port" when TryPort(value, out int port) => this with { Port = port },
        "images.localChat" => this with { LocalChat = string.Equals(value, "True", StringComparison.Ordinal) },
        "images.localSize" when value is "1" or "2" or "3" => this with { LocalSize = value[0] - '0' },
        "images.openai" => this with { Cloud = string.Equals(value, "True", StringComparison.Ordinal) },
        "images.openaiModel" when value is "1" or "2" => this with { CloudModel = value[0] - '0' },
        "images.openaiSize" when value is "1" or "2" => this with { CloudSize = value[0] - '0' },
        _ => this,
    };

    internal string Lines() =>
        (Port == 7860 ? string.Empty : "images.port=" + Port.ToString(CultureInfo.InvariantCulture) + "\n")
        + (LocalChat ? "images.localChat=True\n" : string.Empty)
        + (LocalSize == 0 ? string.Empty : "images.localSize=" + LocalSize.ToString(CultureInfo.InvariantCulture) + "\n")
        + (Cloud ? "images.openai=True\n" : string.Empty)
        + (CloudModel == 0 ? string.Empty : "images.openaiModel=" + CloudModel.ToString(CultureInfo.InvariantCulture) + "\n")
        + (CloudSize == 0 ? string.Empty : "images.openaiSize=" + CloudSize.ToString(CultureInfo.InvariantCulture) + "\n");
}
