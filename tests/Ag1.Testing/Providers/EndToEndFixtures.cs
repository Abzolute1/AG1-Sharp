using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Ag1.Contracts.Model;
using Ag1.Domain.Providers;

namespace Ag1.Testing.Providers;

/// <summary>
/// The committed end-to-end fixtures (plan revision 68, design notes C5): for each protocol
/// and scenario, one event stream per model request, <c>fixtures/providers/&lt;protocol&gt;/end-to-end/&lt;scenario&gt;/NN.sse</c>,
/// written by <see cref="SseScript"/> from the scenario's neutral script, and the fixture server's responder that
/// replays them in order. One placeholder is declared, <see cref="Receipts"/>.
/// </summary>
public static partial class EndToEndFixtures
{
    /// <summary>
    /// Replaced with the receipt ids the request names, in the order of their first appearance, each written as a JSON
    /// string inside the JSON string that holds a call's arguments (so <c>\"vrf_…\",\"vrf_…\"</c>).
    /// </summary>
    public const string Receipts = "{{receipts}}";

    /// <summary>The model every Anthropic stream names.</summary>
    public const string AnthropicModel = "claude-opus-5-5";

    /// <summary>The model every OpenAI-compatible stream names.</summary>
    public const string LocalModel = "local";

    /// <summary>The fixtures' folder of a protocol.</summary>
    public static string Folder(ProviderProtocol protocol) => protocol == ProviderProtocol.Anthropic ? "anthropic" : "openai";

    /// <summary>The directory of one scenario's fixtures.</summary>
    public static string DirectoryOf(ProviderProtocol protocol, string scenario) =>
        RepositoryPaths.Fixture("providers", Folder(protocol), "end-to-end", scenario);

    /// <summary>The file name of request <paramref name="index"/>, from 0: <c>01.sse</c> for the first.</summary>
    public static string FileName(int index) => (index + 1).ToString("00", CultureInfo.InvariantCulture) + ".sse";

    /// <summary>The streams of <paramref name="script"/>, one per request, as <paramref name="protocol"/> writes them.</summary>
    public static IReadOnlyList<string> Render(ProviderProtocol protocol, IReadOnlyList<IReadOnlyList<ModelEvent>> script) =>
        [.. script.Select(answer => SseScript.For(protocol, answer, protocol == ProviderProtocol.Anthropic ? AnthropicModel : LocalModel))];

    /// <summary>Writes <paramref name="script"/>'s streams as the scenario's files, removing any others.</summary>
    public static void WriteTo(ProviderProtocol protocol, string scenario, IReadOnlyList<IReadOnlyList<ModelEvent>> script)
    {
        string directory = Directory.CreateDirectory(DirectoryOf(protocol, scenario)).FullName;
        foreach (string stale in Directory.GetFiles(directory, "*.sse"))
        {
            File.Delete(stale);
        }

        IReadOnlyList<string> streams = Render(protocol, script);
        for (int index = 0; index < streams.Count; index++)
        {
            File.WriteAllBytes(Path.Combine(directory, FileName(index)), Encoding.UTF8.GetBytes(streams[index]));
        }
    }

    /// <summary>The scenario's committed streams, in the order of their names.</summary>
    public static IReadOnlyList<string> Read(ProviderProtocol protocol, string scenario)
    {
        string directory = DirectoryOf(protocol, scenario);
        return Directory.Exists(directory)
            ? [.. Directory.GetFiles(directory, "*.sse").Order(StringComparer.Ordinal).Select(static path => Encoding.UTF8.GetString(File.ReadAllBytes(path)))]
            : [];
    }

    /// <summary>The scenario's committed file names, in order.</summary>
    public static IReadOnlyList<string> FileNames(ProviderProtocol protocol, string scenario)
    {
        string directory = DirectoryOf(protocol, scenario);
        return Directory.Exists(directory)
            ? [.. Directory.GetFiles(directory, "*.sse").Select(static path => Path.GetFileName(path)).Order(StringComparer.Ordinal)]
            : [];
    }

    /// <summary>
    /// The responder that replays the scenario: each model request gets the next committed stream, its placeholder
    /// replaced from that request; a tokenizer request, a 404; a model request past the last stream, a 500 that says so.
    /// </summary>
    public static Func<FixtureRequest, FixtureAnswer> Responder(ProviderProtocol protocol, string scenario)
    {
        IReadOnlyList<string> streams = Read(protocol, scenario);
        if (streams.Count == 0)
        {
            throw new InvalidOperationException($"No end-to-end fixtures for '{scenario}' in {Folder(protocol)}.");
        }

        int next = 0;
        return request =>
        {
            // Neither the tokenizer nor the window (plan revision 121, C20) is a model request: the profile's own stand.
            if (string.Equals(request.Target, "/tokenize", StringComparison.Ordinal) || string.Equals(request.Target, "/props", StringComparison.Ordinal))
            {
                return FixtureAnswer.Text(404, "not found");
            }

            int index = Interlocked.Increment(ref next) - 1;
            return index < streams.Count
                ? FixtureAnswer.EventStream(Fill(streams[index], request))
                : FixtureAnswer.Text(500, $"the scenario '{scenario}' has {streams.Count} answers; this is request {index + 1}");
        };
    }

    /// <summary>The stream with its placeholder replaced from <paramref name="request"/>.</summary>
    public static string Fill(string stream, FixtureRequest request)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(request);
        string ids = string.Join(',', ReceiptIds(request).Select(static id => "\\\"" + id + "\\\""));
        return stream.Replace(Receipts, ids, StringComparison.Ordinal);
    }

    /// <summary>The receipt ids the request's body names, in the order of their first appearance.</summary>
    public static IReadOnlyList<string> ReceiptIds(FixtureRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return [.. ReceiptId().Matches(Encoding.UTF8.GetString(request.Body.Span)).Select(static match => match.Value).Distinct(StringComparer.Ordinal)];
    }

    [GeneratedRegex("vrf_[0-9a-f]{32}", RegexOptions.None, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex ReceiptId();
}
