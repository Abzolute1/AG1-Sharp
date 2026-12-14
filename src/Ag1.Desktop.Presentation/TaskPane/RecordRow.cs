using System.Globalization;
using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Presentation.TaskPane;

/// <summary>
/// One recorded thing as the Evidence, Episodes and Plans tabs show it (plan revision 80, design notes
/// C25): a heading, a title, a line of detail and the time it was recorded, all from the event, or from the event and the
/// one that settled it. The text in it is the model's or a tool's, never trusted.
/// </summary>
/// <param name="Key">What the row is of, so that the event that settles it finds it.</param>
/// <param name="Heading">What kind of record it is, for example "Check passed".</param>
/// <param name="Title">What it is about.</param>
/// <param name="Detail">The rest, on one line; possibly empty.</param>
/// <param name="At">When it was recorded.</param>
public sealed record RecordRow(string Key, string Heading, string Title, string Detail, DateTimeOffset At)
{
    /// <summary>Its time of day, in local time.</summary>
    public string Time => At.ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture);

    /// <summary>Whether it has a line of detail.</summary>
    public bool HasDetail => Detail.Length > 0;

    /// <summary>The automation id of a plan's "Read the plan" button (C26); its key is the plan's id.</summary>
    public string ReadId => "details.plan." + Key;

    /// <summary>The name of a plan's "Read the plan" button.</summary>
    public string ReadName => "Read the plan " + Title;

    /// <summary>What a screen reader says for the row.</summary>
    public string AccessibleName => string.Join(". ", new[] { Heading, Title, Detail, Time }.Where(static part => part.Length > 0));

    /// <summary>A verification receipt.</summary>
    internal static RecordRow Of(VerificationRecorded receipt, DateTimeOffset at)
    {
        var detail = new List<string> { string.Create(CultureInfo.CurrentCulture, $"exit code {receipt.ExitCode}") };
        if (receipt.Results is { } results)
        {
            detail.Add(string.Create(CultureInfo.CurrentCulture, $"{results.Total} tests, {results.FailedTests.Count} failed, {results.Skipped} skipped"));
        }

        if (receipt.Baseline)
        {
            detail.Add("baseline");
        }

        return new RecordRow(TypedId.Format(receipt.ReceiptId), "Check " + Words(receipt.Status.ToString()), $"{receipt.VerifierId} ({Words(receipt.Kind.ToString())})", string.Join(" · ", detail), at);
    }

    /// <summary>An artifact.</summary>
    internal static RecordRow Of(ArtifactRecorded artifact, DateTimeOffset at)
    {
        string title = artifact.FileReference is { Length: > 0 } file ? file + (artifact.Lines is { Length: > 0 } lines ? " " + lines : string.Empty) : TypedId.Format(artifact.ArtifactId);
        return new RecordRow(TypedId.Format(artifact.ArtifactId), "Artifact: " + Words(artifact.Kind.ToString()), title, string.Create(CultureInfo.CurrentCulture, $"from {artifact.Tool} · {Size(artifact.Bytes)}"), at);
    }

    /// <summary>A lease as it was granted: for how long, not a countdown (C3 allows two timers).</summary>
    internal static RecordRow Of(LeaseGranted lease, DateTimeOffset at) =>
        new("lease " + TypedId.Format(lease.ArtifactId), "Lease", TypedId.Format(lease.ArtifactId), string.Create(CultureInfo.CurrentCulture, $"held for {lease.Minutes} min from {at.ToLocalTime():HH:mm}"), at);

    /// <summary>An episode as it was opened.</summary>
    internal static RecordRow Of(EpisodeOpened episode, DateTimeOffset at) =>
        new(TypedId.Format(episode.EpisodeId), "Episode open", episode.Title, string.Empty, at);

    /// <summary>A plan as it was submitted.</summary>
    internal static RecordRow Of(GoalPlanSubmitted plan, DateTimeOffset at) =>
        new(TypedId.Format(plan.PlanId), "Plan submitted", TypedId.Format(plan.PlanId), "waiting for the owner's answer", at);

    /// <summary>A size in bytes, KiB or MiB.</summary>
    internal static string Size(long bytes) => bytes switch
    {
        < 1024 => string.Create(CultureInfo.CurrentCulture, $"{bytes} bytes"),
        < 1024 * 1024 => string.Create(CultureInfo.CurrentCulture, $"{bytes / 1024.0:0.#} KiB"),
        _ => string.Create(CultureInfo.CurrentCulture, $"{bytes / 1024.0 / 1024.0:0.#} MiB"),
    };

    /// <summary>An enumeration's name in lower-case words: <c>ReviewRequired</c> reads "review required".</summary>
    internal static string Words(string name)
    {
        var words = new StringBuilder(name.Length + 4);
        foreach (char c in name)
        {
            if (char.IsUpper(c) && words.Length > 0)
            {
                words.Append(' ');
            }

            words.Append(char.ToLowerInvariant(c));
        }

        return words.ToString();
    }
}
