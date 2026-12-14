using Ag1.Contracts.Model;
using Ag1.Testing;

namespace Ag1.Cli.Tests.Support;

/// <summary>
/// A committed transcript without its request digests (design spec revision 21, S-P3-44): a run through a real
/// Host makes requests that carry the Host's own boundary key and real tool output, so it replays the responses
/// only. The deterministic replays check the digests.
/// </summary>
internal static class ResponsesOnly
{
    /// <summary>Writes the responses of <c>fixtures/transcripts/p3-&lt;name&gt;.jsonl</c> into <paramref name="folder"/> and returns the file.</summary>
    public static string Of(string name, string folder)
    {
        Transcript committed = Transcript.Parse(File.ReadAllText(RepositoryPaths.Fixture("transcripts", $"p3-{name}.jsonl")));
        var responses = new Transcript(committed.Seed, [.. committed.Entries.Select(static entry => entry with { ExpectRequestDigest = null })]);
        string path = Path.Combine(folder, $"p3-{name}.responses.jsonl");
        File.WriteAllText(path, responses.Format());
        return path;
    }
}
