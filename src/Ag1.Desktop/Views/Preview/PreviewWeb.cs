using System.Buffers;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Preview;
using Ag1.Domain.Preview;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace Ag1.Desktop.Views.Preview;

/// <summary>
/// The preview's WebView2 (design spec P9.0, P9.3 rules 6 and 7; plan revision 167), with every rule of the network record: an
/// InPrivate profile in a folder of its own, so that nothing a page stores outlives the app; no developer tools, downloads, new windows,
/// permission prompts, outside apps, sign-in prompts or Save As; no navigation away from the page's own file server, said in one line;
/// each request to the server carrying its key, and every other one put to the Host before it goes, refused when the Host says no; WebRTC
/// gone, so no address of this computer leaves by it. The page's console comes from the DevTools protocol, and its scripts run through it.
/// </summary>
internal sealed class PreviewWeb
{
    /// <summary>
    /// The browser's switches: the page runs at full speed while the window is covered or the app is in the background, since the model
    /// checks a game or an animation while the user looks elsewhere; WebRTC never reaches out by UDP.
    /// </summary>
    private const string Arguments =
        "--disable-features=CalculateNativeWinOcclusion --disable-background-timer-throttling --disable-renderer-backgrounding "
        + "--disable-backgrounding-occluded-windows --force-webrtc-ip-handling-policy --webrtc-ip-handling-policy=disable_non_proxied_udp";

    /// <summary>Takes WebRTC out of every document before its own scripts run.</summary>
    private const string NoPeerConnections = """
        (() => {
          for (const name of ['RTCPeerConnection', 'webkitRTCPeerConnection', 'RTCDataChannel', 'RTCSessionDescription', 'RTCIceCandidate']) {
            try { Object.defineProperty(window, name, { value: undefined, configurable: false, writable: false }); } catch (e) { }
          }
        })();
        """;

    private readonly WebView2 _view;
    private readonly PreviewDesk _desk;
    private readonly HashSet<string> _refused = new(StringComparer.Ordinal);
    private readonly List<CoreWebView2DevToolsProtocolEventReceiver> _receivers = [];
    private readonly PreviewFrames _frames = new();
    private CoreWebView2Environment? _environment;
    private Task? _ready;
    private TaskCompletionSource<string?>? _loading;
    private readonly string _key = PreviewKeys.NewKey();
    private bool _boardTrusted;

    public PreviewWeb(WebView2 view, PreviewDesk desk)
    {
        _view = view;
        _desk = desk;
    }

    private PreviewPage Page => _desk.Page;

    /// <summary>Whether the browser was started: it was the first time a page was opened.</summary>
    public bool Started => _environment is not null;

    /// <summary>
    /// Closes the browser and waits, a few seconds at most, for its processes to end, so that none of them holds the app's data folder
    /// after the app has gone.
    /// </summary>
    public async Task CloseAsync()
    {
        if (_environment is not { } environment)
        {
            return;
        }

        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        environment.BrowserProcessExited += (_, _) => exited.TrySetResult();
        _loading?.TrySetResult("the app closed");
        _view.Close();
        try
        {
            await exited.Task.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(true);
        }
        catch (TimeoutException)
        {
            // The app closes anyway; the browser's processes end on their own once its window is gone.
        }
    }

    /// <summary>Loads <paramref name="address"/>, the page's own; null once loaded, or why it did not.</summary>
    public async Task<string?> LoadAsync(Uri address, CancellationToken cancellationToken)
    {
        CoreWebView2 core = await CoreAsync().ConfigureAwait(true);
        SettleFor(core, board: Page.Board is not null);
        return await LoadingAsync(() => core.Navigate(address.AbsoluteUri), cancellationToken).ConfigureAwait(true);
    }

    /// <summary>
    /// Evaluates <paramref name="expression"/> as <see cref="EvaluateAsync"/> does, in the newest document of a frame whose address
    /// <paramref name="matches"/>, in its own process's session when it has one; null when no such document is loaded.
    /// </summary>
    public async Task<string?> EvaluateInFrameAsync(string expression, Func<string, bool> matches, CancellationToken cancellationToken)
    {
        CoreWebView2 core = await CoreAsync().ConfigureAwait(true);
        if (_frames.ContextOf(matches) is not { } found)
        {
            return null;
        }

        string parameters = Evaluation(expression, found.Context);
        Task<string> call = found.Session.Length == 0
            ? core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", parameters).AsTask()
            : core.CallDevToolsProtocolMethodForSessionAsync(found.Session, "Runtime.evaluate", parameters).AsTask();
        return await call.WaitAsync(cancellationToken).ConfigureAwait(true);
    }

    /// <summary>Sends <paramref name="json"/> to the board, while the pane shows the board it loaded; to nothing else.</summary>
    public void Post(string json)
    {
        if (_boardTrusted && Page.Board is not null && _view.CoreWebView2 is { } core)
        {
            core.PostWebMessageAsJson(json);
        }
    }

    /// <summary>
    /// The browser's settings for the next document: messages to the app only for the board; the browser's own zoom only for a page, since
    /// the board zooms itself.
    /// </summary>
    private static void SettleFor(CoreWebView2 core, bool board)
    {
        core.Settings.IsWebMessageEnabled = board;
        core.Settings.IsZoomControlEnabled = !board;
    }

    /// <summary>Loads the page again; null once loaded, or why it did not.</summary>
    public async Task<string?> ReloadAsync(CancellationToken cancellationToken)
    {
        CoreWebView2 core = await CoreAsync().ConfigureAwait(true);
        return await LoadingAsync(core.Reload, cancellationToken).ConfigureAwait(true);
    }

    /// <summary>The DevTools protocol's answer to <c>Runtime.evaluate</c> of <paramref name="expression"/>, awaited, by value, without a gesture.</summary>
    public async Task<string> EvaluateAsync(string expression, CancellationToken cancellationToken)
    {
        CoreWebView2 core = await CoreAsync().ConfigureAwait(true);
        return await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", Evaluation(expression, null)).AsTask().WaitAsync(cancellationToken).ConfigureAwait(true);
    }

    /// <summary>The answer to <paramref name="method"/> of the DevTools protocol on the top document, as JSON: how a picture is taken (plan revision 183).</summary>
    public async Task<string> DevToolsAsync(string method, string parameters, CancellationToken cancellationToken)
    {
        CoreWebView2 core = await CoreAsync().ConfigureAwait(true);
        return await core.CallDevToolsProtocolMethodAsync(method, parameters).AsTask().WaitAsync(cancellationToken).ConfigureAwait(true);
    }

    /// <summary>The parameters of <c>Runtime.evaluate</c>: awaited, by value, without a gesture, in <paramref name="context"/> when given.</summary>
    private static string Evaluation(string expression, long? context)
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

    /// <summary>The user closed the pane: the page goes, and its scripts stop.</summary>
    public void Clear()
    {
        _loading?.TrySetResult("the user closed the preview");
        _view.CoreWebView2?.Navigate("about:blank");
    }

    private Task<CoreWebView2> CoreAsync()
    {
        _ready ??= StartAsync();
        return Ready();

        async Task<CoreWebView2> Ready()
        {
            await _ready.ConfigureAwait(true);
            return _view.CoreWebView2;
        }
    }

    private async Task<string?> LoadingAsync(Action start, CancellationToken cancellationToken)
    {
        _loading?.TrySetResult("another page was opened");
        var loading = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _loading = loading;
        _refused.Clear();
        start();
        using CancellationTokenRegistration late = cancellationToken.Register(() => loading.TrySetResult("it did not finish loading in time"));
        return await loading.Task.ConfigureAwait(true);
    }

    private async Task StartAsync()
    {
        string folder = Path.Combine(SingleInstance.DataDirectory(), "preview-browser");
        var options = new CoreWebView2EnvironmentOptions { AdditionalBrowserArguments = Arguments, AllowSingleSignOnUsingOSPrimaryAccount = false };
        _environment = await CoreWebView2Environment.CreateWithOptionsAsync(string.Empty, folder, options).AsTask().ConfigureAwait(true);
        CoreWebView2ControllerOptions controller = _environment.CreateCoreWebView2ControllerOptions();
        controller.IsInPrivateModeEnabled = true;
        controller.ProfileName = "preview";
        await _view.EnsureCoreWebView2Async(_environment, controller).AsTask().ConfigureAwait(true);
        CoreWebView2 core = _view.CoreWebView2;
        Settle(core.Settings);
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        // No handler may throw back into the browser, which ends the app for it: a failure is recorded and said in the console.
        core.WebResourceRequested += (_, args) => Safely(() => OnRequested(args));
        core.WebResourceResponseReceived += (_, args) => Safely(() => OnAnswered(args));
        core.NavigationStarting += (_, args) => Safely(() => OnNavigating(args));
        core.FrameNavigationStarting += (_, args) => Safely(() => args.Cancel = Away(args.Uri) || FrameAway(args.Uri));
        core.NavigationCompleted += (_, args) => Safely(() => OnNavigated(args));
        core.SourceChanged += (_, args) => Safely(() =>
        {
            // A document that changed its own address without loading a new one (history.pushState) is not the board it may claim to be.
            if (!args.IsNewDocument)
            {
                _boardTrusted = false;
            }
        });
        core.WebMessageReceived += (_, args) => Safely(() => OnMessage(args));
        core.DocumentTitleChanged += (_, _) => Safely(() => Page.Titled(core.DocumentTitle));
        core.NewWindowRequested += (_, args) =>
        {
            args.Handled = true;
            Page.NavigationRefused(args.Uri);
        };
        core.DownloadStarting += (_, args) =>
        {
            args.Cancel = true;
            args.Handled = true;
            Page.Logged(new PreviewLine("preview", "A download was refused: the preview saves nothing."));
        };
        core.PermissionRequested += (_, args) =>
        {
            args.State = CoreWebView2PermissionState.Deny;
            args.Handled = true;
        };
        core.ScriptDialogOpening += (_, args) =>
        {
            Page.Logged(new PreviewLine("dialog", $"{args.Kind}: {args.Message}"));
            if (args.Kind == CoreWebView2ScriptDialogKind.Alert)
            {
                args.Accept();
            }
        };
        core.BasicAuthenticationRequested += (_, args) => args.Cancel = true;
        core.LaunchingExternalUriScheme += (_, args) => args.Cancel = true;
        core.SaveAsUIShowing += (_, args) => args.Cancel = true;
        _ = await core.AddScriptToExecuteOnDocumentCreatedAsync(NoPeerConnections).AsTask().ConfigureAwait(true);
        _ = await core.AddScriptToExecuteOnDocumentCreatedAsync(PreviewKeys.Script(_key)).AsTask().ConfigureAwait(true);
        await ListenAsync(core).ConfigureAwait(true);
    }

    /// <summary>Hears the page's console and follows its frames, through the DevTools protocol.</summary>
    private async Task ListenAsync(CoreWebView2 core)
    {
        foreach (string name in PreviewDevTools.Events)
        {
            // Each receiver is kept for the browser's life: one the collector took would leave the browser calling into freed code, which
            // ends the app (it did, at the first console line after a collection).
            CoreWebView2DevToolsProtocolEventReceiver receiver = core.GetDevToolsProtocolEventReceiver(name);
            receiver.DevToolsProtocolEventReceived += (_, args) => Safely(() =>
            {
                string json = args.ParameterObjectAsJson;
                if (string.Equals(name, PreviewDevTools.ConsoleCalled, StringComparison.Ordinal) && PreviewKeys.Of(json, _key) is { } key)
                {
                    // The pane's own key, pressed in a page or frame (plan revision 179): acted on, and never a line of the page's console.
                    _desk.KeyPressed(key);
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
            receiver.DevToolsProtocolEventReceived += (_, args) => Safely(() => OnFrameEvent(args.SessionId ?? string.Empty, name, args.ParameterObjectAsJson));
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
        _frames.Seen(session, name, json);
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        if (string.Equals(name, "Target.attachedToTarget", StringComparison.Ordinal) && root.TryGetProperty("sessionId", out JsonElement attached) && attached.GetString() is { } child)
        {
            _ = HearAsync(child);
        }
        else if (string.Equals(name, "Runtime.executionContextCreated", StringComparison.Ordinal) && Page.Board is { } board && root.TryGetProperty("context", out JsonElement context)
            && context.TryGetProperty("id", out JsonElement id) && id.TryGetInt64(out long created)
            && board.MockupOf(_frames.AddressOf(session, created)) is { } file)
        {
            Page.FrameLoading(file);
        }
    }

    /// <summary>Hears a frame's own process as the page's: its console, its documents and what the browser says of it.</summary>
    private async Task HearAsync(string session)
    {
        try
        {
            CoreWebView2 core = _view.CoreWebView2;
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
        string? at = context is { } id ? _frames.AddressOf(session, id) : null;
        at ??= session.Length > 0 ? _frames.AddressOf(session) : null;
        return board.MockupOf(at ?? address);
    }

    /// <summary>
    /// A message of the page: taken only from the board, while the pane shows the board it navigated to, and only from its top document,
    /// whose exact address it must carry; the desk reads it against the board's few shapes.
    /// </summary>
    private void OnMessage(CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (!_boardTrusted || Page.Board is not { } board || !string.Equals(args.Source, board.Address.AbsoluteUri, StringComparison.Ordinal))
        {
            return;
        }

        string json = args.WebMessageAsJson;
        if (json.Length <= BoardMessages.MostCharacters)
        {
            _desk.Said(json);
        }
    }

    /// <summary>
    /// A navigation of the page: away from its file server it is cancelled. The board is trusted from the start of a real navigation to its
    /// own address, which only the Host's file server answers, until the next navigation or a change of address without a new document.
    /// </summary>
    private void OnNavigating(CoreWebView2NavigationStartingEventArgs args)
    {
        _frames.Reset();
        _boardTrusted = Page.Board is { } board && string.Equals(args.Uri, board.Address.AbsoluteUri, StringComparison.Ordinal);
        args.Cancel = Away(args.Uri);
        if (args.Cancel)
        {
            _boardTrusted = false;
        }
    }

    /// <summary>No developer tools, no autofill, no saved passwords, no status bar, no host objects, no messages to the app, no dialogs of its own.</summary>
    private static void Settle(CoreWebView2Settings settings)
    {
        settings.AreDevToolsEnabled = false;
        settings.AreDefaultScriptDialogsEnabled = false;
        settings.AreHostObjectsAllowed = false;
        settings.IsWebMessageEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        settings.IsReputationCheckingRequired = false;
    }

    /// <summary>Whether a navigation leaves the page's own file server: it is cancelled, and the pane and the model are told.</summary>
    private bool Away(string address)
    {
        // A web address is answered when it is requested, with no content, so the page stays (OnRequested): cancelling a navigation here
        // leaves the browser waiting for a document that never comes, and every script after it waits too.
        if (address.StartsWith("about:", StringComparison.Ordinal) || (Uri.TryCreate(address, UriKind.Absolute, out Uri? to) && (Page.Owns(to) || to.Scheme is "http" or "https")))
        {
            return false;
        }

        Page.NavigationRefused(address);
        return true;
    }

    /// <summary>
    /// On the board (plan revision 177), a mockup's frame that goes to another site is stopped before it starts, so that its document stays
    /// where it is, as the model's reads of it do; the pane and the model are told, as for a page.
    /// </summary>
    private bool FrameAway(string address)
    {
        if (Page.Board is null || address.StartsWith("about:", StringComparison.Ordinal) || (Uri.TryCreate(address, UriKind.Absolute, out Uri? to) && Page.Owns(to)))
        {
            return false;
        }

        Page.NavigationRefused(address);
        return true;
    }

    /// <summary>Runs a handler of the browser's; what it throws is recorded in the app's log and the page's console, never thrown back.</summary>
    private void Safely(Action handler)
    {
        try
        {
            handler();
        }
        catch (Exception failed) when (failed is not OutOfMemoryException)
        {
            Faults.Record(failed, "preview");
            Page.Logged(new PreviewLine("preview", "The preview met an error and went on: " + failed.Message));
        }
    }

    private void OnNavigated(CoreWebView2NavigationCompletedEventArgs args)
    {
        string? failed = args.IsSuccess
            ? args.HttpStatusCode >= 400 ? $"the file server answered {args.HttpStatusCode}" : null
            : $"the browser said {args.WebErrorStatus}";
        _loading?.TrySetResult(failed);
    }

    /// <summary>The page's own server gets its key; data and blob addresses stay inside the page; every other address is the Host's to allow.</summary>
    private void OnRequested(CoreWebView2WebResourceRequestedEventArgs args)
    {
        if (Uri.TryCreate(args.Request.Uri, UriKind.Absolute, out Uri? address) && Page.Owns(address) && Page.Key is { } key)
        {
            args.Request.Headers.SetHeader(PreviewMethods.KeyHeader, key);
            return;
        }

        if (address is { Scheme: "data" or "blob" or "about" })
        {
            return;
        }

        // The page, or a frame of it, going to another site: no content, which keeps the page where it is, and one line that says so.
        if (args.ResourceContext == CoreWebView2WebResourceContext.Document)
        {
            args.Response = _environment!.CreateWebResourceResponse(null, 204, "No Content", string.Empty);
            _ = _refused.Add(args.Request.Uri);
            Page.NavigationRefused(args.Request.Uri);
            return;
        }

        // An address of this computer or its network written out, or anything but https: refused at once, in every level.
        if (PreviewSiteRules.Settled(args.Request.Uri) is { } settled)
        {
            Refuse(args, args.Request.Uri);
            Page.Refused(new PreviewBlockedBody(args.Request.Method, args.Request.Uri, settled.Reason ?? PreviewReasons.NotAllowed, settled.Address));
            return;
        }

        Windows.Foundation.Deferral deferral = args.GetDeferral();
        _ = DecideAsync(args, deferral, args.Request.Uri);
    }

    private async Task DecideAsync(CoreWebView2WebResourceRequestedEventArgs args, Windows.Foundation.Deferral deferral, string location)
    {
        string method = args.Request.Method;
        try
        {
            PreviewSiteResultBody said = await _desk.SiteAsync(location, CancellationToken.None).ConfigureAwait(true);
            if (!said.Allowed)
            {
                Refuse(args, location);
                Page.Refused(new PreviewBlockedBody(method, location, said.Reason ?? PreviewReasons.NotAllowed, said.Address));
            }
        }
        catch (Exception failed) when (failed is not OutOfMemoryException)
        {
            // What could not be decided does not go: the page is told no, and the console says why.
            Faults.Record(failed, "preview");
            Page.Logged(new PreviewLine("preview", "A request could not be decided, so it was refused: " + failed.Message + " Address: " + location));
            Safely(() => Refuse(args, location));
        }
        finally
        {
            Safely(deferral.Complete);
        }
    }

    /// <summary>Answers the request in the browser with a 403 of no content, so that nothing is sent.</summary>
    private void Refuse(CoreWebView2WebResourceRequestedEventArgs args, string location)
    {
        args.Response = _environment!.CreateWebResourceResponse(null, 403, "Forbidden", "Content-Type: text/plain");
        _ = _refused.Add(location);
    }

    private void OnAnswered(CoreWebView2WebResourceResponseReceivedEventArgs args)
    {
        if (!_refused.Remove(args.Request.Uri))
        {
            Page.Answered(args.Request.Method, args.Request.Uri, args.Response.StatusCode);
        }
    }
}
