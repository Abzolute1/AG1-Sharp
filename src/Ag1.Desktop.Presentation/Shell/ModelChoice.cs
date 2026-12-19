using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// One profile in the model picker (P1; v11, stage D): its id, its model's name, a muted word of where it runs, whether it is in
/// use, how much it can think, the provider it is grouped under, and whether the owner keeps it in the menu.
/// </summary>
/// <param name="Id">The profile's id, which <c>model.set</c> names.</param>
/// <param name="Name">The model's name as shown: what a local server serves, when it said, else the profile's in words.</param>
/// <param name="Detail">Where it runs, in a word or two.</param>
/// <param name="InUse">Whether the session talks to it.</param>
/// <param name="TakesEffort">Whether its provider takes an effort (the Anthropic API; audit P11).</param>
public sealed record ModelChoice(string Id, string Name, string Detail, bool InUse, bool TakesEffort)
{
    /// <summary>How much it can think: the slider's stops, a switch, or nothing (stage D).</summary>
    public ReasoningLevels Reasoning { get; init; } = ReasoningLevels.None;

    /// <summary>The group "More models" lists it under: its provider, or where it runs.</summary>
    public string Provider { get; init; } = string.Empty;

    /// <summary>Whether the menu lists it at its top; until the Host says (<c>model.show</c>), every model is.</summary>
    public bool Shown { get; init; } = true;

    /// <summary>Hide only the generated local instance suffix in the composer. The menu keeps the complete name.</summary>
    public string ComposerName
    {
        get
        {
            const string marker = "-ag1-";
            int end = Name.LastIndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (!Local || end < 1)
            {
                return Name;
            }

            string id = Name[(end + marker.Length)..];
            if (id.Length is < 6 or > 64 || !id.All(char.IsAsciiHexDigit))
            {
                return Name;
            }

            string title = Name[..end];
            if (title.StartsWith("qwen", StringComparison.OrdinalIgnoreCase) && title.Length > 4 && char.IsAsciiDigit(title[4]))
            {
                string[] parts = title[4..].Split('-');
                for (int i = 1; i < parts.Length; i++)
                {
                    string part = parts[i];
                    if (part.Length > 1 && part[^1] is 'b' or 'B' && part[..^1].TrimStart('a', 'A').All(char.IsAsciiDigit))
                    {
                        parts[i] = part.ToUpperInvariant();
                    }
                }

                return "Qwen " + string.Join(' ', parts);
            }

            return title;
        }
    }

    /// <summary>Whether it runs on this PC: the menu says so after its name.</summary>
    public bool Local { get; init; }

    /// <summary>Only the library's loopback endpoint can be started by Desktop. Other local servers manage their own models.</summary>
    public bool ManagedLocal { get; init; }

    internal static bool UsesLibrary(ModelProfileBody profile) =>
        profile.Local && string.Equals(profile.Origin, "http://127.0.0.1:8080", StringComparison.Ordinal);

    /// <summary>
    /// Whether it costs something per token, as the Host states its price (row D-P8-115): not on this PC, not free, and with a known rate.
    /// A goal on it starts with the Standard limits; on any other, with Overnight.
    /// </summary>
    public bool Priced { get; init; }

    /// <summary>Whether a session can use it now (provider setup: its provider connected, its support not planned); the menu offers only those.</summary>
    public bool Available { get; init; } = true;

    /// <summary>Whether the model offers Ultra, the harness's own orchestrated agents (cloud models only); the switch shows only then.</summary>
    public bool Ultra { get; init; }

    /// <summary>For a model on this PC: how its weights are stored, such as <c>Q4_K_XL</c> (the Host's <c>Variant</c>); null otherwise.</summary>
    public string? Variant { get; init; }

    /// <summary>Whether it takes images, as the Host states it (images of 2026-12-04); null when the Host does not know.</summary>
    public bool? Vision { get; init; }

    /// <summary>The muted words after its name in the menu: "UD-Q4_K_XL · on this PC" for a model on this PC; nothing otherwise.</summary>
    public string Where => !Local ? string.Empty : Variant is { Length: > 0 } variant ? variant + " · on this PC" : "on this PC";

    /// <summary>The automation id of its menu item; the profile's id, as the Models page's cards name it.</summary>
    public string AutomationId => "composer.model." + Id;

    /// <summary>What a screen reader says for its menu item.</summary>
    public string AccessibleName => Name + ", " + Detail + (InUse ? ", in use" : string.Empty);

    /// <summary>
    /// The choice <paramref name="profile"/> is, in use or not, with what the Host states of its model when it does (<paramref name="info"/>:
    /// its name, provider, reasoning levels, whether it is shown and available); a Host before the provider setup states none.
    /// </summary>
    public static ModelChoice Of(ModelProfileBody profile, bool inUse, ModelInfoBody? info)
    {
        ModelChoice choice = Of(profile, inUse);
        return info is null ? choice : choice with
        {
            // A model on this PC is named as the Host reads its file ("Qwen 3.6 35B-A3B"), not by the file name its server serves it as.
            Name = profile.Local && !string.Equals(info.DisplayName, profile.Model, StringComparison.Ordinal) ? info.DisplayName : profile.Served ?? info.DisplayName,
            Variant = profile.Local ? info.Variant : null,
            Reasoning = ReasoningLevels.Of(info.Reasoning),
            Provider = profile.Local ? choice.Provider : ProviderName(info.Provider),
            Shown = info.Shown,
            Available = info.Available,
            Ultra = info.Ultra == true && !profile.Local,
            Priced = !profile.Local && info.Pricing is { Free: not true } price && (price.Input is not null || price.Output is not null),
            Vision = info.Vision,
        };
    }

    /// <summary>A provider's id in words, for More models' groups.</summary>
    public static string ProviderName(string provider) => provider switch
    {
        "anthropic" => "Anthropic",
        "openai" => "OpenAI",
        "google" => "Google",
        "xai" => "xAI",
        "deepseek" => "DeepSeek",
        "mistral" => "Mistral",
        "moonshot" => "Moonshot",
        "openrouter" => "OpenRouter",
        "openai-compatible" => "Your address",
        _ when provider.StartsWith("local", StringComparison.Ordinal) => "On this PC",
        _ => provider,
    };

    /// <summary>The choice <paramref name="profile"/> is, in use or not.</summary>
    public static ModelChoice Of(ModelProfileBody profile, bool inUse)
    {
        ArgumentNullException.ThrowIfNull(profile);
        string shown = new ModelCard(profile, inUse).ShownModel;
        return new(
            profile.Id,
            profile.Served is null ? NameOf(shown) : shown,
            DetailOf(profile),
            inUse,
            string.Equals(profile.Protocol, ModelProtocols.Anthropic, StringComparison.Ordinal))
        {
            Reasoning = ReasoningLevels.Of(profile),
            Provider = DetailOf(profile),
            Local = profile.Local,
            ManagedLocal = UsesLibrary(profile),
        };
    }

    /// <summary>
    /// A model's id in words where its maker's form is known: <c>claude-opus-5-5</c> is <c>Opus 5.5</c>. Any other id is shown as
    /// it is, never guessed at.
    /// </summary>
    public static string NameOf(string model)
    {
        ArgumentNullException.ThrowIfNull(model);
        string[] parts = model.Split('-');
        return parts.Length == 4 && string.Equals(parts[0], "claude", StringComparison.Ordinal) && parts[1].Length > 0 && parts[1].All(char.IsAsciiLetterLower)
            && parts[2].Length > 0 && parts[2].All(char.IsAsciiDigit) && parts[3].Length > 0 && parts[3].All(char.IsAsciiDigit)
            ? char.ToUpperInvariant(parts[1][0]) + parts[1][1..] + " " + parts[2] + "." + parts[3]
            : model;
    }

    /// <summary>Where a profile's model runs, in a word or two: on this machine, on the owner's network, or its provider.</summary>
    public static string DetailOf(ModelProfileBody profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.Local)
        {
            return "On this PC";
        }

        if (profile.Private == true)
        {
            return "Your network";
        }

        if (string.Equals(profile.Protocol, ModelProtocols.Anthropic, StringComparison.Ordinal))
        {
            return "Anthropic";
        }

        return Uri.TryCreate(profile.Origin, UriKind.Absolute, out Uri? origin) ? origin.Host : profile.Origin;
    }
}
