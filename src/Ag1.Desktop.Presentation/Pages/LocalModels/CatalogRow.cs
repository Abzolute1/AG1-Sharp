using Ag1.Contracts.Ipc;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// One model that can be downloaded: a recommended one, or a file of a repository the owner named. Its size, whether it fits this PC
/// (known before the download), its licence and its publisher; "Download", or "In your models" when the file is already there.
/// </summary>
public sealed partial class CatalogRow : ObservableObject
{
    public CatalogRow(HuggingFaceModelBody body)
    {
        ArgumentNullException.ThrowIfNull(body);
        Body = body;
        InLibrary = body.InLibrary;
    }

    /// <summary>What the Host said of it.</summary>
    public HuggingFaceModelBody Body { get; }

    /// <summary>Whether its download was asked for.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDownload))]
    public partial bool IsStarted { get; set; }

    /// <summary>Its name.</summary>
    public string Title => Body.Title;

    /// <summary>Its quantisation, quiet after the name.</summary>
    public string Quantisation => Body.Quantisation ?? string.Empty;

    /// <summary>Its size.</summary>
    public string Size => Measures.Size(Body.Bytes);

    /// <summary>Whether it fits, in words.</summary>
    public string FitWords => Body.Fit.Words;

    /// <summary>How its fit reads: quiet when it fits the graphics card, plain with the outline mark when it does not.</summary>
    public StateTone Tone => StateTones.Of(Body.Fit.Verdict);

    /// <summary>What it is good for, then who publishes it and under which licence.</summary>
    public string Line => string.Join(" · ", new[] { (Body.Summary ?? string.Empty).TrimEnd('.'), Body.Publisher, Body.Licence is { } licence ? "Licence: " + licence : string.Empty }.Where(static part => part.Length > 0));

    /// <summary>Whether a file of its name is in the models folder already.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDownload), nameof(AccessibleName))]
    public partial bool InLibrary { get; internal set; }

    /// <summary>Whether Download is offered.</summary>
    public bool CanDownload => !InLibrary && !IsStarted;

    /// <summary>The automation id of its row; its button adds <c>.download</c>.</summary>
    public string AutomationId => "localmodels.catalog." + Body.Id.Replace('/', '.');

    /// <summary>What a screen reader says of it.</summary>
    public string AccessibleName => string.Join(", ", new[] { Title, Quantisation, Size, FitWords, Body.Licence ?? string.Empty, InLibrary ? "in your models" : string.Empty }.Where(static part => part.Length > 0));
}
