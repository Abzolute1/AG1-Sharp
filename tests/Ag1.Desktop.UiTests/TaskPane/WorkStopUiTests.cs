using Ag1.Desktop.UiTests.Support;
using Ag1.Testing.Models;

namespace Ag1.Desktop.UiTests.TaskPane;

/// <summary>
/// The session panel's stop of a background task (plan revision 95, design notes C39): a running task the
/// model started in the contained tool host shows its filled square; one click ends it, with no question, and once the session
/// has recorded the exit the line offers no stop any more.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class WorkStopUiTests
{
    private const string TaskStop = "details.work.stop.job_";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_running_background_task_is_stopped_by_its_square_and_then_offers_no_stop()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        await host.SetModeAsync("autonomous");
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            ModelScript.Call(("c1", "job", """{"action":"start","command":"Start-Sleep 600"}""")),
            ModelScript.Say("Started.")));
        await host.PromptAsync(session, "Start the watcher.");
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        (await app.ElementAsync("details.toggle", Ct)).Invoke();

        IReadOnlyList<Element> shown = await app.UntilAsync(static visible => visible.Any(static element => element.AutomationId.StartsWith(TaskStop, StringComparison.Ordinal)), "the task's stop", Ct);
        Element stop = shown.First(static element => element.AutomationId.StartsWith(TaskStop, StringComparison.Ordinal));
        Assert.StartsWith("Stop Start-Sleep 600", stop.Name, StringComparison.Ordinal);
        stop.Invoke();

        IReadOnlyList<Element> after = await app.UntilAsync(
            static visible => !visible.Any(static element => element.AutomationId.StartsWith(TaskStop, StringComparison.Ordinal)) && visible.Any(static element => element.AutomationId.StartsWith("details.work.job_", StringComparison.Ordinal)),
            "the task's line without its stop",
            Ct);
        Assert.Contains(after, static element => element.AutomationId.StartsWith("details.work.job_", StringComparison.Ordinal));
        Assert.Equal(1, await host.ExitedJobsAsync(session));
    }
}
