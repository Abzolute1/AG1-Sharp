using Ag1.Contracts.Ipc;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// One download (LocalModels-v11's Downloading section): its title, where it comes from and its stage, a live bar, the bytes of the
/// total, the percent, the speed and the time left in tabular figures; Pause (which keeps what was fetched), Resume and Cancel; a failure
/// in the Host's plain words. It follows the Host's <c>download.progress</c>, four times a second.
/// </summary>
public sealed partial class DownloadRow : ObservableObject
{
    public DownloadRow(DownloadBody body)
    {
        ArgumentNullException.ThrowIfNull(body);
        Body = body;
    }

    /// <summary>Where it is, as the Host said last.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Fraction), nameof(Done), nameof(Percent), nameof(Speed), nameof(Left), nameof(Line), nameof(IsRunning), nameof(CanPause), nameof(CanResume), nameof(IsFailed), nameof(Failure), nameof(IsReady), nameof(KnowsTotal), nameof(AccessibleName))]
    public partial DownloadBody Body { get; set; }

    /// <summary>Whether a request about it is on its way.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>Its id.</summary>
    public string Id => Body.Id;

    /// <summary>What it fetches.</summary>
    public string Title => Body.Title;

    /// <summary>The share fetched, 0 to 1, for the bar; while verifying, the share checked.</summary>
    public double Fraction => Measures.Fraction(Body.BytesDone, Body.BytesTotal);

    /// <summary>Whether the total is known, so the bar can say how far.</summary>
    public bool KnowsTotal => Body.BytesTotal is > 0;

    /// <summary>"3.12 of 7.40 GB".</summary>
    public string Done => Measures.Of(Body.BytesDone, Body.BytesTotal);

    /// <summary>"42%".</summary>
    public string Percent => Measures.Percent(Body.BytesDone, Body.BytesTotal);

    /// <summary>"41.8 MB/s" while fetching; empty otherwise.</summary>
    public string Speed => string.Equals(Body.Stage, DownloadStages.Downloading, StringComparison.Ordinal) ? Measures.Speed(Body.BytesPerSecond) : string.Empty;

    /// <summary>"about 1 min 42 s left" while fetching; the stage's own words otherwise.</summary>
    public string Left => Body.Stage switch
    {
        DownloadStages.Downloading => Measures.Left(Body.SecondsLeft),
        DownloadStages.Resolving => "Finding the file",
        DownloadStages.Verifying => "Checking the file against its published checksum",
        DownloadStages.Unpacking => "Unpacking",
        DownloadStages.Stopped => "Paused",
        DownloadStages.Ready => "Ready",
        _ => string.Empty,
    };

    /// <summary>The quiet line under its title: where it comes from, and which file of how many.</summary>
    public string Line
    {
        get
        {
            string from = string.Equals(Body.Kind, "llamacpp", StringComparison.Ordinal) ? "From llama.cpp's releases on GitHub" : "From Hugging Face";
            return Body.FileCount > 1 ? from + " · file " + Body.FileIndex.ToString(System.Globalization.CultureInfo.InvariantCulture) + " of " + Body.FileCount.ToString(System.Globalization.CultureInfo.InvariantCulture) : from;
        }
    }

    /// <summary>Whether it is fetching, checking or unpacking.</summary>
    public bool IsRunning => Body.Stage is DownloadStages.Resolving or DownloadStages.Downloading or DownloadStages.Verifying or DownloadStages.Unpacking;

    /// <summary>Whether Pause is offered: it is fetching. Pausing keeps what was fetched.</summary>
    public bool CanPause => Body.Stage is DownloadStages.Resolving or DownloadStages.Downloading;

    /// <summary>Whether Resume is offered: stopped or failed, and the Host can continue it.</summary>
    public bool CanResume => Body.Stage is DownloadStages.Stopped or DownloadStages.Failed && Body.Resumable;

    /// <summary>Whether it failed.</summary>
    public bool IsFailed => string.Equals(Body.Stage, DownloadStages.Failed, StringComparison.Ordinal);

    /// <summary>Whether it is done.</summary>
    public bool IsReady => string.Equals(Body.Stage, DownloadStages.Ready, StringComparison.Ordinal);

    /// <summary>Why it failed, in the Host's words; empty otherwise.</summary>
    public string Failure => IsFailed ? (Body.Reason ?? "The download failed.") : string.Empty;

    /// <summary>The automation id of its row; its controls add <c>.pause</c>, <c>.resume</c>, <c>.cancel</c>.</summary>
    public string AutomationId => "localmodels.download." + Body.Id;

    /// <summary>What a screen reader says of it.</summary>
    public string AccessibleName => string.Join(", ", new[] { Title, Done, Percent, Speed, Left, Failure }.Where(static part => part.Length > 0));
}
