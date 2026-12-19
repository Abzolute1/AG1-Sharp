using System.Buffers;
using System.Text;
using System.Text.Json;
using Ag1.Desktop.Presentation.Preview;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace Ag1.Desktop.Views.Preview;

/// <summary>Tracks frame identity and console diagnostics for one WebView, retaining its protocol receivers for the lifetime of the view.</summary>
internal sealed class PreviewDiagnostics(WebView2 view, PreviewDesk desk, Action<Action> safely)
{
    private readonly List<CoreWebView2DevToolsProtocolEventReceiver> _receivers = [];
    internal PreviewFrames Frames { get; } = new();
    internal string Key { get; } = PreviewKeys.NewKey();

    private PreviewPage Page => desk.Page;

    /// <summary>The parameters of <c>Runtime.evaluate</c>: awaited, by value, without a gesture, in <paramref name="context"/> when given.</summary>
    internal static string Evaluation(string expression, long? context)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("expression", expression);
            writer.WriteBoolean("awaitPromise", true);
            writer.WriteBoolean("returnByValue", true);
            writer.WriteBoolean("userGesture", false);
            if (context is { } id)
            {
                writer.WriteNumber("contextId", id);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>Hears the page's console and follows its frames, through the DevTools protocol.</summary>
    internal async Task ListenAsync(CoreWebView2 core)
    {
        foreach (string name in PreviewDevTools.Events)
        {
            // Each receiver is kept for the browser's life: one the collector took would leave the browser calling into freed code, which
            // ends the app (it did, at the first console line after a collection).
            CoreWebView2DevToolsProtocolEventReceiver receiver = core.GetDevToolsProtocolEventReceiver(name);
            receiver.DevToolsProtocolEventReceived += (_, args) => safely(() =>
            {
                string json = args.ParameterObjectAsJson;
                if (string.Equals(name, PreviewDevTools.ConsoleCalled, StringComparison.Ordinal) && PreviewKeys.Of(json, Key) is { } key)
                {
                    // The pane's own key, pressed in a page or frame (plan revision 179): acted on, and never a line of the page's console.
                    desk.KeyPressed(key);
                }
                else if (PreviewDevTools.Line(name, json) is { } line)
                {
                    Page.Logged(line with { Frame = FrameOf(args.SessionId ?? string.Empty, name, json) });
                }
            });
            _receivers.Add(receiver);
        }

        foreach (string name in PreviewFrames.Events)
        {
            CoreWebView2DevToolsProtocolEventReceiver receiver = core.GetDevToolsProtocolEventReceiver(name);
            receiver.DevToolsProtocolEventReceived += (_, args) => safely(() => OnFrameEvent(args.SessionId ?? string.Empty, name, args.ParameterObjectAsJson));
            _receivers.Add(receiver);
        }

        _ = await core.CallDevToolsProtocolMethodAsync("Runtime.enable", "{}").AsTask().ConfigureAwait(true);
        _ = await core.CallDevToolsProtocolMethodAsync("Log.enable", "{}").AsTask().ConfigureAwait(true);
        // The frames of the mockup board (plan revision 177): each frame's documents and script contexts are followed, and a frame that runs
        // in a process of its own is attached as a session of its own, so its console is heard and the model's reads reach it.
        _ = await core.CallDevToolsProtocolMethodAsync("Page.enable", "{}").AsTask().ConfigureAwait(true);
        _ = await core.CallDevToolsProtocolMethodAsync("Target.setAutoAttach", """{"autoAttach":true,"waitForDebuggerOnStart":false,"flatten":true}""").AsTask().ConfigureAwait(true);
    }

    /// <summary>One event of the frames' map; a frame in a process of its own is heard as the page is, and a mockup's new document clears its marks.</summary>
    private void OnFrameEvent(string session, string name, string json)
    {
        Frames.Seen(session, name, json);
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        if (string.Equals(name, "Target.attachedToTarget", StringComparison.Ordinal) && root.TryGetProperty("sessionId", out JsonElement attached) && attached.GetString() is { } child)
        {
            _ = HearAsync(child);
        }
        else if (string.Equals(name, "Runtime.executionContextCreated", StringComparison.Ordinal) && Page.Board is { } board && root.TryGetProperty("context", out JsonElement context)
            && context.TryGetProperty("id", out JsonElement id) && id.TryGetInt64(out long created)
            && board.MockupOf(Frames.AddressOf(session, created)) is { } file)
        {
            Page.FrameLoading(file);
        }
    }

    /// <summary>Hears a frame's own process as the page's: its console, its documents and what the browser says of it.</summary>
    private async Task HearAsync(string session)
    {
        try
        {
            CoreWebView2 core = view.CoreWebView2;
            _ = await core.CallDevToolsProtocolMethodForSessionAsync(session, "Runtime.enable", "{}").AsTask().ConfigureAwait(true);
            _ = await core.CallDevToolsProtocolMethodForSessionAsync(session, "Log.enable", "{}").AsTask().ConfigureAwait(true);
            _ = await core.CallDevToolsProtocolMethodForSessionAsync(session, "Page.enable", "{}").AsTask().ConfigureAwait(true);
        }
        catch (Exception gone) when (gone is not OutOfMemoryException)
        {
            // The frame went before it could be heard: a new document of it is attached again.
            Faults.Record(gone, "preview");
        }
    }

    /// <summary>The mockup a console line came from, on the board: by its script context, its frame's own process, or the address it names.</summary>
    private string? FrameOf(string session, string name, string json)
    {
        if (Page.Board is not { } board)
        {
            return null;
        }

        (long? context, string? address) = PreviewDevTools.Source(name, json);
        string? at = context is { } id ? Frames.AddressOf(session, id) : null;
        at ??= session.Length > 0 ? Frames.AddressOf(session) : null;
        return board.MockupOf(at ?? address);
    }
}
