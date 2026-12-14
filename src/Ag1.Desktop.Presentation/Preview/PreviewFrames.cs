using System.Text.Json;

namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// Which document of the preview each script context and DevTools session belongs to (design spec P9.0b, plan revision 177), from the
/// events the DevTools protocol sends: so that a console line is told by the frame it came from, and a read or a script of the model runs
/// in the frame it names. A mockup's frame may run in the page's own process, its contexts then reported in the page's session, or in a
/// process of its own, attached as a session of its own; both are followed. The newest document of a file wins, since a frame that reloads
/// has its new document loaded behind the old one for a moment.
/// </summary>
public sealed class PreviewFrames
{
    /// <summary>The events this map follows, each to be sent to <see cref="Seen"/>.</summary>
    public static IReadOnlyList<string> Events { get; } =
    [
        "Target.attachedToTarget", "Target.detachedFromTarget", "Target.targetInfoChanged", "Runtime.executionContextCreated",
        "Runtime.executionContextDestroyed", "Runtime.executionContextsCleared", "Page.frameNavigated", "Page.frameDetached",
    ];

    private readonly Lock _gate = new();
    private readonly Dictionary<string, string> _targets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _urls = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Session, long Context), (string Frame, long Order)> _contexts = [];
    private long _order;

    /// <summary>The sessions of frames in processes of their own, attached now.</summary>
    public IReadOnlyList<string> Sessions
    {
        get
        {
            lock (_gate)
            {
                return [.. _targets.Keys];
            }
        }
    }

    /// <summary>Takes one event <paramref name="name"/> of the session <paramref name="session"/> (empty for the page's own).</summary>
    public void Seen(string session, string name, string json)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(json);
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        lock (_gate)
        {
            switch (name)
            {
                case "Target.attachedToTarget" when Text(root, "sessionId") is { } attached && root.TryGetProperty("targetInfo", out JsonElement info) && Text(info, "targetId") is { } target:
                    _targets[attached] = target;
                    _urls[target] = Text(info, "url") ?? string.Empty;
                    break;
                case "Target.detachedFromTarget" when Text(root, "sessionId") is { } detached:
                    if (_targets.Remove(detached, out string? gone))
                    {
                        _ = _urls.Remove(gone);
                    }

                    Clear(detached);
                    break;
                case "Target.targetInfoChanged" when root.TryGetProperty("targetInfo", out JsonElement changed) && Text(changed, "targetId") is { } changedTarget && _urls.ContainsKey(changedTarget):
                    _urls[changedTarget] = Text(changed, "url") ?? string.Empty;
                    break;
                case "Runtime.executionContextCreated" when root.TryGetProperty("context", out JsonElement context) && context.TryGetProperty("id", out JsonElement id) && id.TryGetInt64(out long contextId)
                    && context.TryGetProperty("auxData", out JsonElement aux) && aux.TryGetProperty("isDefault", out JsonElement isDefault) && isDefault.ValueKind == JsonValueKind.True
                    && Text(aux, "frameId") is { } frame:
                    _contexts[(session, contextId)] = (frame, ++_order);
                    break;
                case "Runtime.executionContextDestroyed" when root.TryGetProperty("executionContextId", out JsonElement destroyed) && destroyed.TryGetInt64(out long destroyedId):
                    _ = _contexts.Remove((session, destroyedId));
                    break;
                case "Runtime.executionContextsCleared":
                    Clear(session);
                    break;
                case "Page.frameNavigated" when root.TryGetProperty("frame", out JsonElement navigated) && Text(navigated, "id") is { } navigatedId:
                    _urls[navigatedId] = Text(navigated, "url") ?? string.Empty;
                    break;
                case "Page.frameDetached" when Text(root, "frameId") is { } detachedFrame && !_targets.ContainsValue(detachedFrame):
                    _ = _urls.Remove(detachedFrame);
                    break;
            }
        }
    }

    /// <summary>The address of the document a script context of <paramref name="session"/> belongs to; null when it is not known.</summary>
    public string? AddressOf(string session, long context)
    {
        lock (_gate)
        {
            return _contexts.TryGetValue((session, context), out (string Frame, long Order) found) ? _urls.GetValueOrDefault(found.Frame) : null;
        }
    }

    /// <summary>The address of the document a session of its own shows; null for the page's own session, or one not known.</summary>
    public string? AddressOf(string session)
    {
        lock (_gate)
        {
            return _targets.TryGetValue(session, out string? target) ? _urls.GetValueOrDefault(target) : null;
        }
    }

    /// <summary>
    /// The session and script context of the newest document whose address <paramref name="matches"/>; null when none is loaded.
    /// </summary>
    public (string Session, long Context)? ContextOf(Func<string, bool> matches)
    {
        ArgumentNullException.ThrowIfNull(matches);
        lock (_gate)
        {
            KeyValuePair<(string Session, long Context), (string Frame, long Order)>? newest = null;
            foreach (KeyValuePair<(string Session, long Context), (string Frame, long Order)> pair in _contexts)
            {
                if (_urls.TryGetValue(pair.Value.Frame, out string? url) && matches(url) && (newest is null || pair.Value.Order > newest.Value.Value.Order))
                {
                    newest = pair;
                }
            }

            return newest?.Key;
        }
    }

    /// <summary>Forgets every frame: the page was left.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _contexts.Clear();
            _targets.Clear();
            _urls.Clear();
        }
    }

    private void Clear(string session)
    {
        foreach ((string Session, long Context) key in _contexts.Keys.Where(key => string.Equals(key.Session, session, StringComparison.Ordinal)).ToList())
        {
            _ = _contexts.Remove(key);
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
