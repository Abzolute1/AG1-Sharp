namespace Ag1.Contracts.Ipc;

/// <summary>The words of <see cref="ProviderBody"/> and <see cref="ModelInfoBody"/> (provider setup of 2026-12-03).</summary>
public static class ProviderWords
{
    /// <summary>A provider on the internet, reached with a key.</summary>
    public const string Cloud = "cloud";

    /// <summary>Create only. Older Hosts refuse this id instead of replacing their custom server.</summary>
    public const string AddServer = "add-custom-server";

    /// <summary>A model server on this PC, found by the Host itself: no file, variable or key.</summary>
    public const string Local = "local";

    /// <summary>The owner's own OpenAI-compatible address.</summary>
    public const string Address = "address";

    /// <summary>The wire exists and the model works with tools on it.</summary>
    public const string Ready = "ready";

    /// <summary>It works, but only for some models or without control of its reasoning; the note says which.</summary>
    public const string Limited = "limited";

    /// <summary>It needs an adapter this build does not have yet; it cannot be chosen.</summary>
    public const string Planned = "planned";

    /// <summary>The provider accepted the key, or the server answered.</summary>
    public const string CheckOk = "ok";

    /// <summary>The provider refused the key (401 or 403).</summary>
    public const string CheckRefused = "refused";

    /// <summary>The provider could not be reached; the key was kept unchecked.</summary>
    public const string CheckUnreachable = "unreachable";

    /// <summary>The provider answered with another failure.</summary>
    public const string CheckFailed = "failed";

    /// <summary>A reasoning control of levels, such as low, medium and high.</summary>
    public const string Effort = "effort";

    /// <summary>A reasoning that can be turned on and off, with levels while it is on.</summary>
    public const string ToggleEffort = "toggle+effort";

    /// <summary>A reasoning of thinking levels, as Gemini names them.</summary>
    public const string Level = "level";

    /// <summary>No reasoning control is known, or none is sent: the model's own default only.</summary>
    public const string NoReasoning = "none";
}
