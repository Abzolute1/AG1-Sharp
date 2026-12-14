using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// The model's name in the composer (plan revision 138): what the local server serves once it said; while it has not, the local
/// profile in use is named as a server not reached, never by its placeholder id; a profile with a real model name keeps it.
/// </summary>
public sealed class ModelNameTests
{
    [Theory]
    [InlineData("local", null, true, "The model on this PC")]
    [InlineData("local", "Qwen3.6-35B-A3B-UD-Q4_K_XL", true, "Qwen3.6-35B-A3B-UD-Q4_K_XL")]
    [InlineData("local", null, false, "local")]
    [InlineData("qwen", null, true, "qwen")]
    public void The_shown_name_is_the_served_model_or_says_the_server_was_not_reached(string model, string? served, bool inUse, string shown) =>
        Assert.Equal(shown, new ModelCard(new ModelProfileBody("local", ModelProtocols.OpenAiCompat, model, 200_000, 32_768, Local: true, "http://127.0.0.1:8080", NeedsKey: false, 600_000, 60_000) { Served = served }, inUse).ShownModel);
}
