using System.CommandLine;
using Ag1.Contracts.Ipc;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s local models settings &lt;id&gt; [--set key=value]... [--reset] [--pin backend | --unpin]</c>: a model's settings, each with what
/// it does, its value and the suggestion for this PC, and the exact <c>llama-server</c> command line they give.
/// </summary>
internal static class LocalSettingsCommand
{
    public static Command Create(CliContext context)
    {
        var id = new Argument<string>("id") { Description = "The model's id, as 'ag1s local models' lists it." };
        var set = new Option<string[]>("--set") { Description = "Change a setting, as key=value; an empty value goes back to the suggestion. May be given more than once.", AllowMultipleArgumentsPerToken = false };
        var reset = new Option<bool>("--reset") { Description = "Forget this model's own values; every setting follows the suggestion again." };
        var pin = new Option<string?>("--pin") { Description = "Always run this model on this backend, by its id." };
        var unpin = new Option<bool>("--unpin") { Description = "Run this model on the default backend." };
        var command = new Command("settings", "Show or change a model's settings, with what each one does.") { id, set, reset, pin, unpin };
        command.SetAction((parsed, token) => RunAsync(context, parsed.GetValue(id)!, parsed.GetValue(set) ?? [], parsed.GetValue(reset), parsed.GetValue(pin), parsed.GetValue(unpin), token));
        return command;
    }

    private static Task<int> RunAsync(CliContext context, string id, string[] set, bool reset, string? pin, bool unpin, CancellationToken cancellationToken) =>
        Admin.WithHostAsync(context, start: true, async link =>
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string pair in set)
            {
                int equals = pair.IndexOf('=', StringComparison.Ordinal);
                if (equals <= 0)
                {
                    context.Terminal.WriteError($"ag1s: '{pair}' is not key=value, such as contextLength=32768. The keys are listed by:  ag1s local models settings {id}");
                    return ExitCodes.Usage;
                }

                values[pair[..equals].Trim()] = pair[(equals + 1)..];
            }

            LocalSettingsBody body = reset
                ? await link.CallAsync<LocalModelRefBody, LocalSettingsBody>(LocalMethods.SettingsReset, new LocalModelRefBody(id), cancellationToken).ConfigureAwait(false)
                : values.Count > 0 || pin is not null || unpin
                    ? await link.CallAsync<LocalSettingsWriteBody, LocalSettingsBody>(LocalMethods.SettingsWrite, new LocalSettingsWriteBody(id, values, PinBackend: pin is not null || unpin, BackendId: unpin ? null : pin), cancellationToken).ConfigureAwait(false)
                    : await link.CallAsync<LocalModelRefBody, LocalSettingsBody>(LocalMethods.SettingsRead, new LocalModelRefBody(id), cancellationToken).ConfigureAwait(false);
            Write(context, body);
            return ExitCodes.Success;
        }, cancellationToken);

    private static void Write(CliContext context, LocalSettingsBody body)
    {
        foreach (SettingBody setting in body.Settings)
        {
            string shown = setting.Effective ?? "llama.cpp's default";
            string where = setting.Value is not null ? setting.Suggested is { } suggested && !string.Equals(suggested, setting.Value, StringComparison.Ordinal) ? $"yours; suggested {suggested}" : "yours" : setting.Suggested is not null ? "suggested" : string.Empty;
            context.Terminal.Write($"{setting.Label}: {shown}{(where.Length > 0 ? $"  ({where})" : string.Empty)}{(setting.Advanced ? "  [advanced]" : string.Empty)}\n");
            context.Terminal.Write($"    {setting.Key}. {setting.Explanation}\n");
        }

        context.Terminal.Write($"Backend: {body.BackendId ?? "the default"}\n");
        context.Terminal.Write($"Fit: {body.Fit.Words}\n");
        context.Terminal.Write($"llama-server {body.CommandLine}\n");
    }
}
