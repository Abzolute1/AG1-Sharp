using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Ag1.Contracts.Model;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Kernel.Tests.Support;

/// <summary>
/// A model whose every answer is made from the request it answers: for a test that must name an id the Kernel minted
/// and returned in a tool result. Each step is called once, in order, with every request made so far.
/// </summary>
internal sealed partial class ReactiveModel(params Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>[] steps) : IModelProvider<ModelRequest, ModelEvent>
{
    private readonly List<ModelRequest> _requests = [];

    /// <summary>Every request made, in order.</summary>
    public IReadOnlyList<ModelRequest> Requests => _requests;

    /// <summary>
    /// The ids of one family (for example <c>ent</c>) a request's last tool result names, in order. The family <c>tdo</c> is the
    /// to-do items, which the model is shown by their short ids (<c>t1</c>, <c>t2</c>, ...): those of the items the call touched
    /// (<c>item</c> or <c>items</c>), not the roster of open items every receipt also carries.
    /// </summary>
    public static IReadOnlyList<string> Ids(ModelRequest request, string prefix) =>
        request.Messages.OfType<ToolResultMessage>().LastOrDefault() is { } result
            ? string.Equals(prefix, "tdo", StringComparison.Ordinal)
                ? [.. TodoPattern().Matches(Touched(result.Content)).Select(static match => match.Groups["id"].Value).Distinct(StringComparer.Ordinal)]
                : [.. IdPattern().Matches(result.Content).Select(static match => match.Value).Where(id => id.StartsWith(prefix + "_", StringComparison.Ordinal)).Distinct(StringComparer.Ordinal)]
            : [];

    /// <summary>The part of a to-do receipt after its roster of open items: the item or items the call touched.</summary>
    private static string Touched(string content)
    {
        int item = content.IndexOf("\"item", StringComparison.Ordinal);
        return item < 0 ? content : content[item..];
    }

    public async IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        _requests.Add(request);
        int step = _requests.Count - 1;
        IReadOnlyList<ModelEvent> events = step < steps.Length ? steps[step](_requests) : [new Stop(StopReason.EndTurn)];
        foreach (ModelEvent modelEvent in events)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return modelEvent;
        }

        await Task.CompletedTask;
    }

    [GeneratedRegex("[a-z]{3}_[0-9a-f]{32}", RegexOptions.None, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex IdPattern();

    [GeneratedRegex("\"id\":\"(?<id>t[0-9]+)\"", RegexOptions.None, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex TodoPattern();
}
