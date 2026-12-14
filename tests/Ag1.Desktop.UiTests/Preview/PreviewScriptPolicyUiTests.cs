using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Desktop.UiTests.Preview;

/// <summary>
/// A preview script on a page whose own policy forbids making code from strings (<c>script-src 'self'</c>, no <c>'unsafe-eval'</c>): the
/// pane still runs the model's code there, an expression and a body alike, in a page and in a mockup's frame, as it did before the page's
/// parser came to decide which the code is (2026-12-10). The pane runs it through the DevTools protocol, whose evaluation is not held to the
/// page's policy; the page's own inline script, which the policy refuses, shows that the policy is in force.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class PreviewScriptPolicyUiTests
{
    private const string Policy = "<meta http-equiv=\"Content-Security-Policy\" content=\"script-src 'self'\">";

    private const string Strict = "<!DOCTYPE html><html><head>" + Policy + "<title>Strict page</title></head><body><h1>Strict</h1>"
        + "<script>document.title = 'inline ran';</script></body></html>";

    private const string StrictMockup = "<!DOCTYPE html><html><head>" + Policy + "<title>Strict mockup</title></head><body><h1>Strict mockup</h1>"
        + "<script>document.title = 'inline ran';</script></body></html>";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_script_runs_as_an_expression_and_as_a_body_on_a_page_and_in_a_mockup_whose_policy_forbids_eval()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        await using DesktopApp app = await OwnerApp.LaunchAsync(host, Ct);
        await host.PreviewAttached.WaitAsync(TimeSpan.FromSeconds(60), Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            Call("c1", "preview", Json(("action", "open"), ("target", "strict.html"))),
            Call("c2", "preview", Json(("action", "script"), ("code", "document.title"))),
            Call("c3", "preview", Json(("action", "script"), ("code", "const a = 20;\nreturn a + document.querySelectorAll('h1').length + 21;"))),
            Call("c4", "mockup", Json(("name", "strict"), ("html", StrictMockup))),
            Call("c5", "preview", Json(("action", "script"), ("frame", "strict"), ("code", "document.title"))),
            Call("c6", "preview", Json(("action", "script"), ("frame", "strict"), ("code", "const h = document.querySelector('h1');\nreturn h.textContent.length;"))),
            ModelScript.Say("Done.")));
        await File.WriteAllTextAsync(Path.Combine(host.WorkspaceOf(session), "strict.html"), Strict, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        await host.ApproveEverythingAsync();
        await host.PromptAsync(session, "Check the strict page and the strict mockup.");

        TestClient owner = await host.OwnerClientAsync();
        Assert.Equal("Strict page", await ResultAsync(owner, session, "c2"));
        Assert.Equal("42", await ResultAsync(owner, session, "c3"));
        Assert.Equal("Strict mockup", await ResultAsync(owner, session, "c5"));
        Assert.Equal("13", await ResultAsync(owner, session, "c6"));
    }

    private static async Task<string> ResultAsync(TestClient owner, string session, string call)
    {
        CallResultBody body = await owner.CallAsync<CallResultReadBody, CallResultBody>(UiMethods.ConversationResult, new CallResultReadBody(SessionId.Parse(session), call));
        if (body.IsError == true)
        {
            return "failed: " + body.Detail;
        }

        using JsonDocument data = JsonDocument.Parse(body.Text);
        return data.RootElement.GetProperty("text").GetString()!;
    }

    private static IReadOnlyList<Contracts.Model.ModelEvent> Call(string id, string tool, string arguments) => ModelScript.Call((id, tool, arguments));

    private static string Json(params (string Name, string Value)[] fields) => Evidence.MockupReviewTests.Json(fields);
}
