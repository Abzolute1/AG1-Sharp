using System.CommandLine;
using Ag1.Cli.Hosting;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s session send &lt;session&gt; (--prompt &lt;text&gt; | --prompt-file &lt;file&gt;) [--detach]</c> (2026-12-11): the owner's message
/// into a session that exists, as the desktop's message box sends it: the same <c>prompt.send</c> and the same rules. A session with a turn
/// running or a goal at work is refused with one line, as is one that is not listed. The command waits for the turn to end and prints it as
/// <c>ag1s run --prompt</c> does, with the decision card's offer under it when one was made; with <c>--detach</c> it ends once the turn has
/// started. It never carries a reply's number: a reply typed here is the owner's own words, which is how a card is answered headlessly.
/// </summary>
internal static class SessionSend
{
    /// <summary>The phases, as <c>session.list</c> words them, of a goal that has ended: any other is the session's active goal, and a message waits for it.</summary>
    private static readonly string[] Ended = ["completed", "abandoned"];

    public static Command Create(CliContext context)
    {
        var session = new Argument<string>("session") { Description = "The session id, as 'ag1s session list' shows it." };
        var prompt = new Option<string?>("--prompt") { Description = "The message to send." };
        var promptFile = new Option<string?>("--prompt-file") { Description = "A file that holds the message to send." };
        var detach = new Option<bool>("--detach") { Description = "Return as soon as the turn has started; it keeps running in the Host. 'ag1s session stop' stops it." };
        var command = new Command("send", "Send a message into a session, as the desktop's message box does, and print the turn it starts.");
        command.Arguments.Add(session);
        command.Options.Add(prompt);
        command.Options.Add(promptFile);
        command.Options.Add(detach);
        command.SetAction((parsed, token) => SendAsync(context, parsed.GetValue(session)!, parsed.GetValue(prompt), parsed.GetValue(promptFile), parsed.GetValue(detach), token));
        return command;
    }

    public static async Task<int> SendAsync(CliContext context, string id, string? prompt, string? promptFile, bool detach, CancellationToken cancellationToken)
    {
        if ((prompt is null) == (promptFile is null))
        {
            context.Terminal.WriteError("ag1s: give --prompt or --prompt-file, one of them.");
            return ExitCodes.Usage;
        }

        if (!SessionId.TryParse(id, out SessionId session))
        {
            context.Terminal.WriteError("ag1s: that is not a session id. 'ag1s session list' shows them; each starts with ses_.");
            return ExitCodes.Usage;
        }

        string message;
        try
        {
            message = promptFile is null ? prompt! : await File.ReadAllTextAsync(promptFile, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            context.Terminal.WriteError($"ag1s: {unreadable.Message} Check the file's name and that you can open it.");
            return ExitCodes.Usage;
        }

        if (string.IsNullOrWhiteSpace(message))
        {
            context.Terminal.WriteError("ag1s: the message is empty; there is nothing to send.");
            return ExitCodes.Usage;
        }

        return await Admin.WithHostAsync(context, start: true, link => WorkAsync(context, link, session, message, detach, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Why <paramref name="info"/>'s session takes no message now, in one line; null when it takes one, or when it is not listed (<paramref name="info"/> null).</summary>
    internal static string? Refusal(SessionId session, SessionInfoBody? info) => info switch
    {
        null => $"ag1s: there is no session {session}. 'ag1s session list --all' shows them.",
        { Busy: true, Goal: { } phase } when !Ended.Contains(phase, StringComparer.Ordinal) =>
            $"ag1s: session {session} has a turn of its goal running. To give the goal a message, use 'ag1s goal say {session} \"<text>\"': it starts the goal's next turn. Or stop the turn with 'ag1s session stop {session}'.",
        { Busy: true } => $"ag1s: session {session} has a turn running. Wait for it to end, or stop it with 'ag1s session stop {session}'.",
        { Goal: { } phase } when !Ended.Contains(phase, StringComparer.Ordinal) =>
            $"ag1s: session {session} has an active goal ({phase}); a message of its own goes in once it has ended. To give the goal a message, use 'ag1s goal say {session} \"<text>\"'; 'ag1s goal --help' shows how else to steer it.",
        _ => null,
    };

    private static async Task<int> WorkAsync(CliContext context, HostLink link, SessionId session, string message, bool detach, CancellationToken cancellationToken)
    {
        if (Refusal(session, await SessionRead.FindAsync(link, session, cancellationToken).ConfigureAwait(false)) is { } refused)
        {
            context.Terminal.WriteError(refused);
            return ExitCodes.Failure;
        }

        await link.CallAsync<SubscribeBody, SubscribedBody>(UiMethods.EventsSubscribe, new SubscribeBody(0), cancellationToken).ConfigureAwait(false);
        if (detach)
        {
            Task<TurnResultBody> started = link.CallAsync<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, new PromptSendBody(session, message), cancellationToken);
            return await DetachedTurn.WaitForStartAsync(context, link, session, started, cancellationToken).ConfigureAwait(false);
        }

        // As 'ag1s run --prompt': the turn as it runs, and an interrupt (Ctrl+C) stops it.
        var turns = new TurnSession(context, link, session, script: null);
        using var turn = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using IDisposable interrupt = context.Terminal.OnInterrupt(turn.Cancel);
        TurnResultBody result = await turns.PromptAsync(message, turn.Token).ConfigureAwait(false);

        await WriteOfferAsync(context, link, session, result.TurnId, cancellationToken).ConfigureAwait(false);
        return ExitCodes.For(result);
    }

    /// <summary>
    /// The decision card's offer, when turn <paramref name="turn"/> ended with one: as 'ag1s session read' prints it, so that it can be
    /// answered with a send (also after the turn that would start a large goal, which the harness offers to plan first, 2026-12-11).
    /// </summary>
    internal static async Task WriteOfferAsync(CliContext context, HostLink link, SessionId session, TurnId turn, CancellationToken cancellationToken)
    {
        ConversationBody read = await link.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session, 1, null), cancellationToken).ConfigureAwait(false);
        if (read.Turns.FirstOrDefault(one => one.TurnId == turn)?.Offer is { } offer)
        {
            context.Terminal.Write("\n" + SessionRead.OfferPart(offer) + (offer is { Origin: not null, State: OfferStates.Open } ? $"\nanswer: ag1s session send {session} --prompt \"{offer.Choices[0]}\"\n" : string.Empty));
        }
    }
}
