namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// What "Search settings" searches (the v13 boards): every page's name, and every setting and group on it by the words its row or label
/// shows, with a few words a person might type instead ("zoom" for the interface size, "keys" for the providers). A setting found is
/// brought into view on its page by its name.
/// </summary>
public static class SettingsIndex
{
    /// <summary>Every setting and group Settings shows, in the pages' order and each page's own.</summary>
    public static IReadOnlyList<SettingsEntry> All { get; } =
    [
        new("settings", "Start with Windows", "startup login boot launch"),
        new("settings", "Show notifications", "toast alert approval goal"),
        new("settings", "Folder for new sessions", "workspace default directory project"),
        new("settings", "Access level", "permission mode default read only ask bypass"),
        new("settings", "Windows Hello", "approval fingerprint face pin verify"),
        new("settings", "Dates and numbers", "language locale format region time"),
        new("settings", "Version", "build release about"),
        new("appearance", "Colour theme", "color dark light graphite palette"),
        new("appearance", "Time of day greetings", "home screen new chat start welcome heading"),
        new("appearance", "Show model thinking", "reasoning hide thought process"),
        new("appearance", "Interface size", "zoom scale bigger smaller ui"),
        new("appearance", "Text size", "font size conversation chat reading"),
        new("appearance", "Code text size", "font size monospace diff command"),
        new("appearance", "Density", "compact comfortable roomy spacing rows"),
        new("appearance", "Interface font", "typeface family geist"),
        new("appearance", "Code font", "typeface monospace mono geist"),
        new("appearance", "Ligatures in code", "arrows symbols"),
        new("appearance", "Width of the conversation", "column narrow wide full"),
        new("appearance", "Reduce motion", "animation animations"),
        new("appearance", "Hide this window from screenshots", "capture recording privacy screen"),
        new("models", "Providers", "api key keys anthropic openai google cloud connected add a provider"),
        new("models", "Your own server", "address openai format endpoint"),
        new("models", "Show in the model menu", "picker hide models list"),
        new("models", "Model for new sessions", "default model"),
        new("models", "Reasoning level for new sessions", "default effort thinking"),
        new("models", "Ultra for new sessions", "ultra"),
        new("models", "OpenAI Images", "picture image generation openai gpt image api cost cloud sunburst flare image size"),
        new("models.local", "Your models", "local gguf llama model file"),
        new("models.local", "Download a model", "catalog hugging face"),
        new("models.local", "Local images", "images pictures generation qwen 2.1 turbo start stop generate edit diffusion webui sd-server port size"),
        new("models.local", "Backends", "llama.cpp llama-server backend folder"),
        new("models.local", "Chat model server", "keep server running stop close gpu memory llama"),
        new("models.usage", "By model", "tokens cost spend"),
        new("models.usage", "By session", "tokens cost spend"),
        new("models.usage", "Spend limits", "budget limit cost money"),
        new("access", "Level", "read only ask for permission bypass full access mode"),
        new("access", "Folders the model may work in", "workspace"),
        new("access", "Toolchains it may run", "tools"),
        new("access", "Approval cards", "approval card small full details popup ask question"),
        new("models.agents", "Agents at the same time", "subagents workers parallel"),
        new("models.agents", "Ultra", "ultra"),
        new("models.memories", "About you", "memories remember preferences about me always never prefer forget delete edit"),
        new("models.memory", "Your models", "working memory context window compaction auto"),
        new("models.skills", "Your skills", "skill skills instructions slash command bundled enable turn on"),
        new("connections", "Your servers", "mcp server tools installed turn off update"),
        new("connections", "Add a server", "mcp install program address manually"),
        new("connections", "Discover", "mcp directory catalog registry browse"),
        new("connections.github", "Account", "github sign in connect browser cli token disconnect"),
        new("connections.github", "Every other repository", "access default read write"),
        new("connections.github", "Models on this PC", "local access limit"),
        new("connections.github", "Cloud models", "access limit"),
        new("connections.github", "Repositories", "repository repo private"),
        new("connections.web", "What it uses", "web search fetch duckduckgo internet"),
        new("connections.web", "Search", "web search provider brave tavily bing duckduckgo region results"),
        new("connections.web", "Brave Search key", "brave api key"),
        new("connections.web", "Tavily key", "tavily api key"),
        new("connections.web", "Site icons", "favicon icons privacy"),
        new("workspaces", "Your folders", "workspace grant project"),
        new("workspaces", "Toolchains", "python node dotnet git tools"),
        new("workspaces", "What each tier can reach", "containment sandbox tiers"),
        new("workspaces", "Where new projects are made", "new project folder documents default create"),
        new("keyboard", "The window", "shortcuts keys hotkeys"),
        new("keyboard", "The approval sheet", "shortcuts keys approve deny"),
        new("about", "Version", "build release"),
        new("about", "Data", "folder location"),
        new("about", "Open logs folder", "logs"),
        new("about", "Licences", "licenses notices open source"),
    ];

    /// <summary>
    /// What <paramref name="query"/> finds: each page whose name holds every word of it, or that holds a setting whose name and other
    /// words hold every word of it, in the list's order, with those settings; nothing for a query of no words.
    /// </summary>
    public static IReadOnlyList<SettingsHit> Find(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        string[] words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0)
        {
            return [];
        }

        var hits = new List<SettingsHit>();
        foreach (SettingsSection page in SettingsSection.All)
        {
            SettingsEntry[] settings = [.. All.Where(entry => string.Equals(entry.Page, page.Page, StringComparison.Ordinal) && Holds(entry.Name + " " + entry.Words, words))];
            if (settings.Length > 0 || Holds(page.Label, words))
            {
                hits.Add(new SettingsHit(page, settings));
            }
        }

        return hits;
    }

    private static bool Holds(string text, string[] words) => words.All(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));
}
