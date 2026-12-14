using System.Globalization;
using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// One provider profile on the Models page (P6.4 contract 3; plan revision 86, design notes C31): what
/// <c>model.list</c> states of it, in words. Nothing here chooses or changes a profile.
/// </summary>
/// <param name="Profile">The profile, as the Host states it.</param>
/// <param name="InUse">Whether the Host's sessions talk to it.</param>
public sealed record ModelCard(ModelProfileBody Profile, bool InUse)
{
    /// <summary>The profile's id.</summary>
    public string Id => Profile.Id;

    /// <summary>The automation id of the card.</summary>
    public string AutomationId => "models.card." + Profile.Id;

    /// <summary>"In use" for the profile the Host's sessions talk to; empty otherwise. Said in words, not by colour alone.</summary>
    public string InUseText => InUse ? "In use" : string.Empty;

    /// <summary>The model's name as shown: what its local server serves, when it said, else the profile's (C34).</summary>
    /// The local server in use that did not say, whose profile names no model but its own id, is named as not reached (plan
    /// revision 138: the owner saw "local" while their server was not running).
    public string ShownModel => Profile.Served
        ?? (InUse && Profile.Local && string.Equals(Profile.Model, Profile.Id, StringComparison.Ordinal) ? "The model on this PC" : Profile.Model);

    /// <summary>The line under a local model in Settings: where it runs and its context window (v11, stage D).</summary>
    public string LocalLine => "On this PC, " + Profile.Origin + " · " + Profile.ContextWindow.ToString("N0", CultureInfo.InvariantCulture) + " tokens of context";

    /// <summary>Whether its server answers, as the Host last read it: Running, or Not running (v11, stage D).</summary>
    public string RunningWords => Profile.Served is null ? "Not running" : "Running";

    /// <summary>The model's name, labelled.</summary>
    public string ModelLine => "Model: " + ShownModel;

    /// <summary>Where the model runs.</summary>
    public string WhereLine => Profile.Local
        ? "Runs on this machine, reached on loopback only (" + Profile.Origin + ")"
        : "Runs at " + Profile.Origin;

    /// <summary>The context window, labelled.</summary>
    public string WindowLine => "Context window: " + Tokens(Profile.ContextWindow);

    /// <summary>The output limit, labelled.</summary>
    public string OutputLine => "Longest answer: " + Tokens(Profile.MaxOutputTokens);

    /// <summary>The effort, or that the provider's default applies.</summary>
    public string EffortLine => "Effort: " + (Profile.Effort ?? "the provider's default");

    /// <summary>The two waits, labelled.</summary>
    public string WaitsLine => "Waits up to " + Duration(Profile.PrefillTimeoutMs) + " for the first output and " + Duration(Profile.IdleTimeoutMs) + " between outputs";

    /// <summary>Whether the provider needs a key.</summary>
    public string KeyLine => Profile.NeedsKey ? "Needs a key" : "Needs no key";

    /// <summary>What a screen reader says for the card.</summary>
    public string AccessibleName => string.Join("; ", new[] { Id, InUseText, ModelLine, WhereLine, WindowLine, OutputLine, EffortLine, WaitsLine, KeyLine }.Where(static part => part.Length > 0));

    /// <summary>A count of tokens, grouped by thousands.</summary>
    public static string Tokens(int count) => count.ToString("N0", CultureInfo.InvariantCulture) + " tokens";

    /// <summary>A wait in whole minutes when it is one, else in seconds.</summary>
    public static string Duration(int milliseconds) => milliseconds % 60_000 == 0
        ? string.Create(CultureInfo.InvariantCulture, $"{milliseconds / 60_000} min")
        : string.Create(CultureInfo.InvariantCulture, $"{milliseconds / 1_000.0:0.#} s");
}
