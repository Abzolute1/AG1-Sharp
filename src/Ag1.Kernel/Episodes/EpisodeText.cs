using System.Text.Json;
using Ag1.Domain.Ports;
using Ag1.Kernel.Execution;

namespace Ag1.Kernel.Episodes;

/// <summary>
/// What retrieval reads of a closed episode (plan revision 38, R4): its title, each claim's statement, and a body of its
/// outcome and its claims' sources as written; and the files its claims cite, whose health is checked.
/// </summary>
/// <param name="Episode">The episode.</param>
/// <param name="Claims">Each claim's statement.</param>
/// <param name="Body">The outcome and every source, separated by spaces.</param>
/// <param name="Files">The <c>file:</c> references among the sources, each path once.</param>
internal sealed record EpisodeText(ClosedEpisode Episode, IReadOnlyList<string> Claims, string Body, IReadOnlyList<(string Path, string Sha256)> Files)
{
    public static EpisodeText From(ClosedEpisode episode)
    {
        using JsonDocument claims = JsonDocument.Parse(episode.ClaimsJson);
        var statements = new List<string>();
        var sources = new List<string>();
        foreach (JsonElement claim in claims.RootElement.EnumerateArray())
        {
            statements.Add(claim.GetProperty("statement").GetString()!);
            sources.AddRange(claim.GetProperty("sources").EnumerateArray().Select(static source => source.GetString()!));
        }

        (string Path, string Sha256)[] files = [.. sources.Select(KernelTools.FileReference).OfType<(string Path, string Sha256)>().DistinctBy(static file => file.Path, StringComparer.Ordinal)];
        return new EpisodeText(episode, statements, string.Join(' ', [episode.Outcome, .. sources]), files);
    }
}
