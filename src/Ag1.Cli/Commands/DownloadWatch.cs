using Ag1.Cli.Hosting;
using Ag1.Contracts.Ipc;

namespace Ag1.Cli.Commands;

/// <summary>
/// Follows a download on the console until it is ready, stopped or failed: one line rewritten in place at a console, one line per stage
/// when the output goes elsewhere. Ctrl+C stops the following, not the download, and says how to stop that. When no report comes for a
/// while (a slow console can miss some), the Host is asked where the download is.
/// </summary>
internal static class DownloadWatch
{
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(2);

    /// <summary>Starts the event stream, so no report is missed by a download about to start.</summary>
    public static Task SubscribeAsync(HostLink link, CancellationToken cancellationToken) =>
        link.CallAsync<SubscribeBody, SubscribedBody>(UiMethods.EventsSubscribe, new SubscribeBody(0), cancellationToken);

    /// <summary>Follows <paramref name="started"/> to its end; the exit code says how it ended.</summary>
    public static async Task<int> FollowAsync(CliContext context, HostLink link, DownloadBody started, CancellationToken cancellationToken)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using IDisposable interrupt = context.Terminal.OnInterrupt(stop.Cancel);
        DownloadBody last = started;
        string? shownStage = null;
        try
        {
            while (!IsOver(last.Stage))
            {
                Show(context, last, ref shownStage);
                last = await NextAsync(context, link, last, stop.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            End(context);
            context.Terminal.Write($"The download goes on in AG1 Sharp. Follow it again with:  ag1s local download watch {last.Id}   or stop it with:  ag1s local download cancel {last.Id}\n");
            return ExitCodes.Success;
        }

        End(context);
        context.Terminal.Write(last.Stage switch
        {
            DownloadStages.Ready => $"Ready. {last.Reason}\n",
            DownloadStages.Stopped => $"Stopped. {last.Reason}\n",
            _ => $"Failed. {last.Reason}\n",
        });
        return string.Equals(last.Stage, DownloadStages.Ready, StringComparison.Ordinal) ? ExitCodes.Success : ExitCodes.Failure;
    }

    private static bool IsOver(string stage) => stage is DownloadStages.Ready or DownloadStages.Stopped or DownloadStages.Failed;

    /// <summary>The next report of the download, or where the Host says it is when none came for a while.</summary>
    private static async Task<DownloadBody> NextAsync(CliContext context, HostLink link, DownloadBody last, CancellationToken cancellationToken)
    {
        using var quiet = new CancellationTokenSource(Quiet, context.Time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, quiet.Token);
        try
        {
            while (true)
            {
                Envelope envelope = await link.Events.ReadAsync(either.Token).ConfigureAwait(false);
                if (string.Equals(envelope.Method, LocalMethods.DownloadProgress, StringComparison.Ordinal)
                    && IpcBody.Decode<DownloadBody>(envelope.Body) is { } report && string.Equals(report.Id, last.Id, StringComparison.Ordinal))
                {
                    return report;
                }
            }
        }
        catch (OperationCanceledException) when (quiet.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            DownloadListBody all = await link.CallAsync<EmptyBody, DownloadListBody>(LocalMethods.DownloadList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
            return all.Downloads.FirstOrDefault(download => string.Equals(download.Id, last.Id, StringComparison.Ordinal)) ?? last;
        }
    }

    private static void Show(CliContext context, DownloadBody download, ref string? shownStage)
    {
        if (context.Terminal.IsInteractive)
        {
            int width = Math.Max(20, context.Terminal.Width - 1);
            context.Terminal.Write("\r" + LocalText.Progress(download, width).PadRight(width));
        }
        else if (!string.Equals(shownStage, download.Stage, StringComparison.Ordinal))
        {
            context.Terminal.Write(LocalText.Progress(download, 200) + "\n");
        }

        shownStage = download.Stage;
    }

    private static void End(CliContext context)
    {
        if (context.Terminal.IsInteractive)
        {
            context.Terminal.Write("\n");
        }
    }
}
