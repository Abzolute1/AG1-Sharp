using Ag1.Contracts.Ipc;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// One llama.cpp backend (Models → Backends): its name and description, which can be changed in place, its build and what it runs on,
/// whether it is the default, the models pinned to it, whether AG1 Sharp downloaded it or it is the owner's own folder used where it
/// lies, and a missing <c>llama-server.exe</c> said plainly. One started by its own command (Strata's launcher, say) says so, and shows
/// that command; a model's llama.cpp settings are not passed to it. Removing it asks first and says what will happen to its folder and to the
/// models pinned to it.
/// </summary>
public sealed partial class BackendRow : ObservableObject
{
    public BackendRow(BackendBody body)
    {
        ArgumentNullException.ThrowIfNull(body);
        Body = body;
        NameText = body.Name;
        DescriptionText = body.Description ?? string.Empty;
    }

    /// <summary>What the Host said of it last.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Id), nameof(Name), nameof(Build), nameof(Version), nameof(Source), nameof(Pinned), nameof(Missing), nameof(Command), nameof(HasCommand), nameof(IsDefault), nameof(IsMissing), nameof(RemoveWords), nameof(AccessibleName))]
    public partial BackendBody Body { get; set; }

    /// <summary>What its name field holds: the name typed, or the Host's.</summary>
    [ObservableProperty]
    public partial string NameText { get; set; }

    /// <summary>What its description field holds.</summary>
    [ObservableProperty]
    public partial string DescriptionText { get; set; }

    /// <summary>Whether its details show in place.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Whether Remove was pressed once and waits for the second press.</summary>
    [ObservableProperty]
    public partial bool IsRemoving { get; set; }

    /// <summary>Whether a request about it is on its way.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>Its id.</summary>
    public string Id => Body.Id;

    /// <summary>Its name.</summary>
    public string Name => Body.Name;

    /// <summary>Its description; empty for none.</summary>
    public string Description => Body.Description ?? string.Empty;

    /// <summary>Whether it is the default.</summary>
    public bool IsDefault => Body.IsDefault;

    /// <summary>Whether its <c>llama-server.exe</c> is gone from its folder.</summary>
    public bool IsMissing => !Body.Present;

    /// <summary>Whether it starts with its own command rather than as <c>llama-server.exe</c> with a model's settings.</summary>
    public bool HasCommand => Body.HasCommand;

    /// <summary>Its own command, the program quoted and its arguments after it; empty for a llama.cpp folder.</summary>
    public string Command => Body.Program is { } program ? "\"" + program + "\"" + (string.IsNullOrEmpty(Body.Arguments) ? string.Empty : " " + Body.Arguments) : string.Empty;

    /// <summary>Its build and what it runs on: "llama.cpp b12606 · CUDA 12"; "Build not known" when its folder does not say.</summary>
    public string Build
    {
        get
        {
            if (Body.HasCommand)
            {
                return OwnCommandWords;
            }

            string version = Body.Version is { Length: > 0 } known ? "llama.cpp " + known : "Build not known";
            return Body.Flavour is { Length: > 0 } flavour ? version + " · " + flavour : version;
        }
    }

    /// <summary>What a backend started by its own command says where a llama.cpp build says its version.</summary>
    public const string OwnCommandWords = "Own command";

    /// <summary>Its build and what it runs on, short, for the row's right edge: "b12606 · CUDA 12"; "Build not known".</summary>
    public string Version
    {
        get
        {
            if (Body.HasCommand)
            {
                return OwnCommandWords;
            }

            string version = Body.Version is { Length: > 0 } known ? known : "Build not known";
            return Body.Flavour is { Length: > 0 } flavour ? version + " · " + flavour : version;
        }
    }

    /// <summary>Where it comes from: the product's own download, or the owner's folder used where it lies.</summary>
    public string Source => Body.HasCommand ? SourceOfCommand : Body.Owned ? "Downloaded by AG1 Sharp" : "Your own folder, used where it lies";

    /// <summary>Where a backend started by its own command comes from, in words.</summary>
    public const string SourceOfCommand = "Starts with its own command; a model's llama.cpp settings are not passed to it";

    /// <summary>The models pinned to it, in words: "Used by Qwen 3.6 35B-A3B"; "No model is pinned to it".</summary>
    public string Pinned => Body.PinnedModels.Count == 0 ? "No model is pinned to it" : "Used by " + Names(Body.PinnedModels);

    /// <summary>A missing <c>llama-server.exe</c>, plainly; empty when it is there.</summary>
    public string Missing => Body.Present ? string.Empty : Body.HasCommand ? "Its program " + Body.Program + " is no longer there, so models cannot run on it" : "llama-server.exe is no longer in its folder, so models cannot run on it";

    /// <summary>What the second press of Remove will do, said before it is pressed.</summary>
    public string RemoveWords
    {
        get
        {
            string folder = Body switch
            {
                { HasCommand: true } => "It is only forgotten: its program " + Body.Program + " is left as it is.",
                { Owned: true } => "Its folder " + Body.Folder + " is deleted, since AG1 Sharp downloaded it.",
                _ => "It is only forgotten: your folder " + Body.Folder + " is left as it is.",
            };
            if (Body.PinnedModels.Count == 0)
            {
                return "Remove " + Body.Name + "? " + folder;
            }

            bool one = Body.PinnedModels.Count == 1;
            return Names(Body.PinnedModels) + (one ? " is" : " are") + " pinned to " + Body.Name + ". Remove it anyway? " + (one ? "That model then uses" : "Those models then use") + " the default backend. " + folder;
        }
    }

    /// <summary>The automation id of its row; its controls add <c>.name</c>, <c>.description</c>, <c>.default</c>, <c>.remove</c>.</summary>
    public string AutomationId => "backends.backend." + Body.Id;

    /// <summary>What a screen reader says of it.</summary>
    public string AccessibleName => string.Join(", ", new[] { Name, IsDefault ? "the default" : string.Empty, Build, Source, Pinned, Missing }.Where(static part => part.Length > 0));

    /// <summary>Whether its name field differs from its name, so leaving the field saves it.</summary>
    public bool NameEdited => !string.Equals(NameText.Trim(), Body.Name, StringComparison.Ordinal);

    /// <summary>Whether its description field differs from its description.</summary>
    public bool DescriptionEdited => !string.Equals(DescriptionText.Trim(), Body.Description ?? string.Empty, StringComparison.Ordinal);

    /// <summary>Takes the Host's word for it; the fields show what the Host holds.</summary>
    public void Take(BackendBody body)
    {
        ArgumentNullException.ThrowIfNull(body);
        Body = body;
        NameText = body.Name;
        DescriptionText = body.Description ?? string.Empty;
        OnPropertyChanged(nameof(Description));
    }

    /// <summary>"A", "A and B", "A, B and C".</summary>
    public static string Names(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return names.Count switch
        {
            0 => string.Empty,
            1 => names[0],
            _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
        };
    }
}
