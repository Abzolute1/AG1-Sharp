using System.CommandLine;
using System.Text;
using Ag1.Cli.Approvals;
using Ag1.Cli.Terminal;
using Ag1.Contracts.Ipc;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s secret set|status|delete &lt;kind&gt; &lt;name&gt;</c> (plan revision 130, design notes H9): the vault
/// from the console, as the desktop's API keys page has it. The value is typed without being shown, sent once to the Host, which
/// asks about it on the approval screen, and never written anywhere by the client; what comes back is a fingerprint only.
/// </summary>
internal static class SecretCommands
{
    public static Command Create(CliContext context)
    {
        var command = new Command("secret", "Store, check or delete a key in the vault, such as a model provider's API key.");
        command.Subcommands.Add(WithSecret(context, "set", "Store a value, typed without being shown; the Host asks you first.", asks: true, (kind, name, script, token) => SetAsync(context, kind, name, script, token)));
        command.Subcommands.Add(WithSecret(context, "status", "Whether a value is stored, and its fingerprint.", asks: false, (kind, name, _, token) => StatusAsync(context, kind, name, token)));
        command.Subcommands.Add(WithSecret(context, "delete", "Delete a stored value; the Host asks you first.", asks: true, (kind, name, script, token) => DeleteAsync(context, kind, name, script, token)));
        return command;
    }

    private static Task<int> SetAsync(CliContext context, string kind, string name, ApprovalScript? script, CancellationToken cancellationToken)
    {
        if (!context.Terminal.IsInteractive)
        {
            context.Terminal.WriteError("ag1s: a secret is typed at a console, never read from a file or a pipe.");
            return Task.FromResult(ExitCodes.Usage);
        }

        context.Terminal.Write($"Value of {kind}/{name} (not shown; Enter to store, Esc to leave): ");
        byte[]? value = ReadHidden(context.Terminal, cancellationToken);
        context.Terminal.Write("\n");
        if (value is not { Length: > 0 })
        {
            context.Terminal.WriteError("ag1s: nothing was stored.");
            return Task.FromResult(ExitCodes.Failure);
        }

        return Admin.WithHostAsync(context, start: true, async link =>
        {
            try
            {
                SecretStatusBody stored = await ControlCall.RunAsync<SecretSetBody, SecretStatusBody>(context, link, UiMethods.SecretSet, new SecretSetBody(kind, name, value), script, cancellationToken).ConfigureAwait(false);
                context.Terminal.Write($"stored  {stored.Kind}/{stored.Name}  fingerprint {stored.Fingerprint8}\n");
                return ExitCodes.Success;
            }
            finally
            {
                Array.Clear(value);
            }
        }, cancellationToken);
    }

    private static Task<int> StatusAsync(CliContext context, string kind, string name, CancellationToken cancellationToken) => Admin.WithHostAsync(context, start: true, async link =>
    {
        SecretStatusBody status = await link.CallAsync<SecretRefBody, SecretStatusBody>(UiMethods.SecretStatus, new SecretRefBody(kind, name), cancellationToken).ConfigureAwait(false);
        context.Terminal.Write(status.Present ? $"stored  {status.Kind}/{status.Name}  fingerprint {status.Fingerprint8}\n" : $"absent  {status.Kind}/{status.Name}\n");
        return ExitCodes.Success;
    }, cancellationToken);

    private static Task<int> DeleteAsync(CliContext context, string kind, string name, ApprovalScript? script, CancellationToken cancellationToken) => Admin.WithHostAsync(context, start: true, async link =>
    {
        SecretStatusBody status = await ControlCall.RunAsync<SecretRefBody, SecretStatusBody>(context, link, UiMethods.SecretDelete, new SecretRefBody(kind, name), script, cancellationToken).ConfigureAwait(false);
        context.Terminal.Write($"deleted  {status.Kind}/{status.Name}\n");
        return ExitCodes.Success;
    }, cancellationToken);

    /// <summary>A line read key by key with nothing echoed, as UTF-8; null when Esc is pressed or the console closes.</summary>
    internal static byte[]? ReadHidden(ITerminal terminal, CancellationToken cancellationToken)
    {
        var typed = new StringBuilder();
        try
        {
            while (terminal.ReadKey(cancellationToken) is { } key)
            {
                switch (key.Key)
                {
                    case ConsoleKey.Enter:
                        return Encoding.UTF8.GetBytes(typed.ToString());
                    case ConsoleKey.Escape:
                        return null;
                    case ConsoleKey.Backspace when typed.Length > 0:
                        typed.Length--;
                        break;
                    default:
                        if (!char.IsControl(key.KeyChar))
                        {
                            typed.Append(key.KeyChar);
                        }

                        break;
                }
            }

            return null;
        }
        finally
        {
            typed.Clear();
        }
    }

    private static Command WithSecret(CliContext context, string name, string description, bool asks, Func<string, string, ApprovalScript?, CancellationToken, Task<int>> run)
    {
        var kind = new Argument<string>("kind") { Description = "The secret's kind, for example provider." };
        var secret = new Argument<string>("name") { Description = "Its name within the kind, for example anthropic." };
        var approveScript = WorkspaceCommands.ApproveScriptOption();
        var command = new Command(name, description);
        command.Arguments.Add(kind);
        command.Arguments.Add(secret);
        if (asks && context.Offline)
        {
            command.Options.Add(approveScript);
        }

        command.SetAction((parsed, token) => Admin.WithScriptAsync(context, parsed.GetValue(approveScript), script => run(parsed.GetValue(kind)!, parsed.GetValue(secret)!, script, token), token));
        return command;
    }
}
