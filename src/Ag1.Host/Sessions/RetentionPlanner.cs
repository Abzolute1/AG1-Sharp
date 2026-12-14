using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.Events;

namespace Ag1.Host.Sessions;

/// <summary>
/// The journal's retention (audit 2026-12-02, J6): its setting, kept in <c>journal-retention.json</c> with a default of keeping
/// everything, and the dry run of what it would cover. A candidate is a closed session, pinned by nobody and running no turn, whose
/// last event is older than the setting; a deleted one is a candidate in the same way. Nothing is removed in this build: removing a
/// session's stored files needs the journal to record that they were removed, so that its own verification expects them gone.
/// </summary>
internal sealed class RetentionPlanner
{
    /// <summary>The longest a setting may keep sessions, in days: a hundred years.</summary>
    public const int MaxDays = 36_500;

    private const string KeepsEverything = "Retention keeps everything, as it does until you set a number of days. Nothing is removed.";

    private const string DryRun =
        "This is a dry run: nothing is removed. The journal keeps every event of these sessions; what retention would remove is the files "
        + "they stored (prompts, answers, tool results), which this version does not remove yet.";

    private readonly string? _path;
    private readonly Lock _gate = new();

    /// <summary>The setting kept in <paramref name="dataDirectory"/>; with none, kept in memory for the Host's life.</summary>
    public RetentionPlanner(string? dataDirectory) => _path = dataDirectory is null ? null : Path.Combine(dataDirectory, "journal-retention.json");

    private int? Memory { get; set; }

    /// <summary>The days a closed session is kept; null keeps everything. A file that cannot be read keeps everything.</summary>
    public int? KeepDays
    {
        get
        {
            lock (_gate)
            {
                if (_path is null || !File.Exists(_path))
                {
                    return Memory;
                }

                try
                {
                    return JsonSerializer.Deserialize(File.ReadAllBytes(_path), SessionLabelsJsonContext.Default.RetentionFile) is { Version: 1, KeepDays: int days and > 0 and <= MaxDays } ? days : null;
                }
                catch (Exception unreadable) when (unreadable is JsonException or IOException or UnauthorizedAccessException)
                {
                    return null;
                }
            }
        }
    }

    /// <summary>Changes the setting; null keeps everything.</summary>
    /// <exception cref="MalformedValueException">The number of days is outside 1 to <see cref="MaxDays"/>.</exception>
    public void Set(int? days)
    {
        if (days is < 1 or > MaxDays)
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, $"Retention keeps sessions 1 to {MaxDays} days after their last event, or keeps everything.");
        }

        lock (_gate)
        {
            Memory = days;
            if (_path is null)
            {
                return;
            }

            File.WriteAllBytes(_path + ".new", JsonSerializer.SerializeToUtf8Bytes(new RetentionFile(1, days), SessionLabelsJsonContext.Default.RetentionFile));
            File.Move(_path + ".new", _path, overwrite: true);
        }
    }

    /// <summary>What retention would cover now, from every session the journal holds as <paramref name="view"/> describes them.</summary>
    public async Task<RetentionPlanBody> PlanAsync(SessionFacts facts, SessionListView view, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(view);
        if (KeepDays is not { } days)
        {
            return new RetentionPlanBody([], 0, 0, KeepsEverything);
        }

        DateTimeOffset before = now - TimeSpan.FromDays(days);
        List<SessionInfoBody> old = [.. (await facts.ListAsync(view with { IncludeArchived = true, IncludeDeleted = true }, cancellationToken).ConfigureAwait(false))
            .Where(one => string.Equals(one.State, "closed", StringComparison.Ordinal) && one.LastActivityUtc is { } last && last < before)];
        int pinned = old.Count(static one => one.Pinned == true);
        int busy = old.Count(static one => one.Pinned != true && one.Busy == true);
        RetentionSessionBody[] wouldGo = [.. old
            .Where(static one => one.Pinned != true && one.Busy != true)
            .OrderBy(static one => one.LastActivityUtc)
            .Select(one => new RetentionSessionBody(one.SessionId, one.Title, one.LastActivityUtc, view.Labels(one.SessionId).DeletedUtc is null ? null : true))];
        return new RetentionPlanBody(wouldGo, pinned, busy, DryRun, days);
    }
}
