using Ag1.Desktop.Presentation.Preview;

namespace Ag1.Desktop.Tests.Preview;

/// <summary>
/// A browser for the preview desk with a page the test describes: the text facts it returns, and the answer to each script. The user's own
/// clicks are the test changing <see cref="Facts"/> between two reads.
/// </summary>
internal sealed class FakeBrowser : IPreviewBrowser
{
    /// <summary>What <see cref="PreviewScripts.Text"/> returns, as the value of <c>Runtime.evaluate</c>.</summary>
    public string Facts { get; set; } = """{"title":"Game","url":"http://127.0.0.1:50123/index.html","text":"Press Enter to start","cut":0,"canvases":[]}""";

    /// <summary>The answer of <c>Runtime.evaluate</c> to any other script, whole.</summary>
    public Func<string, string> Evaluate { get; set; } = static _ => """{"result":{"type":"undefined"}}""";

    /// <summary>A deliberately uncooperative evaluation for timeout tests; it ignores the caller's cancellation token.</summary>
    public TaskCompletionSource<string>? PendingEvaluation { get; set; }

    /// <summary>Why a load fails; null for one that loads.</summary>
    public string? LoadFails { get; set; }

    /// <summary>The addresses loaded, in order.</summary>
    public List<Uri> Loaded { get; } = [];

    /// <summary>How many times the page was reloaded.</summary>
    public int Reloads { get; private set; }

    /// <summary>The scripts run, other than the reads of text and tree.</summary>
    public List<string> Scripts { get; } = [];

    /// <summary>What the page does as it loads, such as a board saying where its frames lie; nothing by default.</summary>
    public Action<Uri>? Loading { get; set; }

    public Task<string?> LoadAsync(Uri address, CancellationToken cancellationToken)
    {
        Loaded.Add(address);
        Loading?.Invoke(address);
        return Task.FromResult(LoadFails);
    }

    /// <summary>How many times the page was let go.</summary>
    public int Unloads { get; private set; }

    public void Unload() => Unloads++;

    public Task<string?> ReloadAsync(CancellationToken cancellationToken)
    {
        Reloads++;
        return Task.FromResult(LoadFails);
    }

    /// <summary>How many times a script, including the reads of text and tree, was run on the top document.</summary>
    public int Evaluations { get; private set; }

    public Task<string> EvaluateAsync(string expression, CancellationToken cancellationToken)
    {
        Evaluations++;
        if (PendingEvaluation is { } pending)
        {
            return pending.Task;
        }

        if (string.Equals(expression, PreviewScripts.Text, StringComparison.Ordinal))
        {
            return Task.FromResult("""{"result":{"type":"object","value":""" + Facts + "}}");
        }

        if (!string.Equals(expression, PreviewScripts.Tree, StringComparison.Ordinal))
        {
            Scripts.Add(expression);
        }

        return Task.FromResult(Evaluate(expression));
    }

    /// <summary>
    /// The documents of the board's frames the test made, by address: what <see cref="PreviewScripts.Text"/> returns in each, as the value of
    /// <c>Runtime.evaluate</c>; any other script in a frame is answered by <see cref="Evaluate"/>.
    /// </summary>
    public Dictionary<string, string> Frames { get; } = new(StringComparer.Ordinal);

    /// <summary>The scripts run in a frame, with the address of the frame they ran in.</summary>
    public List<(string Address, string Expression)> FrameScripts { get; } = [];

    /// <summary>What was sent to the board's page, in order.</summary>
    public List<string> Posted { get; } = [];

    /// <summary>What a read of a frame throws, as the browser does when the frame's document goes while it runs; null for none.</summary>
    public Exception? FrameFails { get; set; }

    public Task<string?> EvaluateInFrameAsync(string expression, Func<string, bool> matches, CancellationToken cancellationToken)
    {
        if (FrameFails is { } failure)
        {
            return Task.FromException<string?>(failure);
        }

        // The newest document wins, as in the browser: the test adds a reloaded frame's document after its old one.
        string? address = Frames.Keys.LastOrDefault(matches);
        if (address is null)
        {
            return Task.FromResult<string?>(null);
        }

        if (string.Equals(expression, PreviewScripts.Text, StringComparison.Ordinal))
        {
            return Task.FromResult<string?>("""{"result":{"type":"object","value":""" + Frames[address] + "}}");
        }

        FrameScripts.Add((address, expression));
        return Task.FromResult<string?>(Evaluate(expression));
    }

    public void Post(string json) => Posted.Add(json);

    /// <summary>The DevTools protocol's calls on the top document, method and parameters, in order (plan revision 183).</summary>
    public List<(string Method, string Parameters)> DevTools { get; } = [];

    /// <summary>The answer to each DevTools protocol call by its method; an empty object for any other.</summary>
    public Func<string, string, string> DevToolsAnswer { get; set; } = static (_, _) => "{}";

    public Task<string> DevToolsAsync(string method, string parameters, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DevTools.Add((method, parameters));
        return Task.FromResult(DevToolsAnswer(method, parameters));
    }
}
