using System.Globalization;
using Ag1.Contracts.Model;

namespace Ag1.Kernel.Tests.Support;

/// <summary>What the completion tests share: a check, a completion that cites receipts, the receipts of a session.</summary>
internal static class CompletionBench
{
    /// <summary>A check of the dotnet verifier's <paramref name="kind"/>.</summary>
    public static IReadOnlyList<ModelEvent> Check(string kind) => CheckBench.Call("check", $$"""{"kind":"{{kind}}","verifier":"dotnet"}""");

    /// <summary>A completion citing <paramref name="receipts"/>.</summary>
    public static IReadOnlyList<ModelEvent> Complete(IEnumerable<string> receipts, string summary = "All tests pass.") =>
        CheckBench.Call("complete", "{\"summary\":\"" + summary + "\",\"evidence\":[" + string.Join(',', receipts.Select(static id => "\"" + id + "\"")) + "]}");

    /// <summary>The receipt ids the tool results so far named, oldest first: what the model was told.</summary>
    public static string[] Receipts(IReadOnlyList<ModelRequest> requests) =>
        [.. requests.SelectMany(static request => ReactiveModel.Ids(request, "vrf")).Distinct(StringComparer.Ordinal)];

    /// <summary>An id that is no receipt at all.</summary>
    public static string Nowhere => "vrf_" + new string('0', 28) + 1234.ToString(CultureInfo.InvariantCulture);
}
