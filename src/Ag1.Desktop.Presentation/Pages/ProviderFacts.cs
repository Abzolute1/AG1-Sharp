namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// What Settings says of each provider of the shipped catalog beside what the Host states (Settings-v11): a short line of the models it
/// gives, the page of its own site where a key is made ("Where do I find my key?"), its mark's file among the desktop's assets, and
/// whether it is one of the main providers or listed under "Another provider". The key pages are the providers' official consoles.
/// </summary>
public static class ProviderFacts
{
    private static readonly Dictionary<string, (string Line, string KeyPage, string? Mark, bool Main)> Known = new(StringComparer.Ordinal)
    {
        ["anthropic"] = ("Claude models", "https://console.anthropic.com/settings/keys", "anthropic.png", true),
        ["openai"] = ("GPT and o-series models", "https://platform.openai.com/api-keys", "openai.png", true),
        ["google"] = ("Gemini models", "https://aistudio.google.com/apikey", "google.png", true),
        ["xai"] = ("Grok models", "https://console.x.ai", "xai.png", true),
        ["deepseek"] = ("DeepSeek models", "https://platform.deepseek.com/api_keys", "deepseek.png", true),
        ["mistral"] = ("Mistral and Codestral models", "https://console.mistral.ai/api-keys", "mistral.ico", false),
        ["moonshot"] = ("Kimi models", "https://platform.moonshot.ai/console/api-keys", null, false),
        ["openrouter"] = ("Many providers' models through one key", "https://openrouter.ai/settings/keys", "openrouter.png", false),
    };

    /// <summary>The catalog's provider for an address of the owner's own.</summary>
    public const string Address = "openai-compatible";

    /// <summary>The line under a provider's name: its models; empty for one not known here.</summary>
    public static string LineOf(string providerId) => Known.TryGetValue(providerId, out var facts) ? facts.Line : string.Empty;

    /// <summary>The page of its own site where a key is made; null for one not known here.</summary>
    public static Uri? KeyPageOf(string providerId) => Known.TryGetValue(providerId, out var facts) ? new Uri(facts.KeyPage) : null;

    /// <summary>Its mark's file name among the assets; null shows its first letter.</summary>
    public static string? MarkOf(string providerId) => Known.TryGetValue(providerId, out var facts) ? facts.Mark : null;

    /// <summary>Whether it is listed on its own under "Add a provider", rather than under "Another provider".</summary>
    public static bool IsMain(string providerId) => Known.TryGetValue(providerId, out var facts) && facts.Main;

    /// <summary>
    /// Whether <paramref name="text"/> is an address an OpenAI-compatible server can be reached at: http or https, a host, nothing after
    /// the path. The words say what is wrong, or are empty when it is fine.
    /// </summary>
    public static (Uri? Address, string Problem) ReadAddress(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return (null, "Type the server's address, such as http://192.168.1.20:8000/v1.");
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? address) || address.Scheme is not ("http" or "https") || address.Host.Length == 0)
        {
            return (null, "That is not an address AG1 Sharp can reach. Enter the full URL, such as https://models.example.com/v1.");
        }

        if (address.UserInfo.Length > 0)
        {
            return (null, "Remove the username or password from the address. Enter an API key in the separate field if needed.");
        }

        return address.Query.Length > 0 || address.Fragment.Length > 0
            ? (null, "Leave out anything after a ? or a # in the address.")
            : (address, string.Empty);
    }
}
