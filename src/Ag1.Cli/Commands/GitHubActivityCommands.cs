using System.CommandLine;
using System.Globalization;
using Ag1.Cli.Terminal;
using Ag1.Contracts.Ipc;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s github activity [--repository owner/name] [--model name] [--limit n]</c> and <c>ag1s github activity clear --yes</c>
/// (2026-12-03): the record of what models did on GitHub, newest first, one line each: when, where, which model, what, how it ended and
/// the page on GitHub; and emptying it, which cannot be undone and so is done only when <c>--yes</c> says so.
/// </summary>
internal static class GitHubActivityCommands
{
    /// <summary>The most entries the Host answers at once.</summary>
    public const int MaxLimit = 500;

    public static Command Create(CliContext context)
    {
        var repository = new Option<string?>("--repository") { Description = "Only this repository, as owner/name." };
        var model = new Option<string?>("--model") { Description = "Only this model, by its name." };
        var limit = new Option<int?>("--limit") { Description = $"The most entries to show, 1 to {MaxLimit}; 50 when left out." };
        var command = new Command("activity", "What models did on GitHub, newest first.");
        command.Options.Add(repository);
        command.Options.Add(model);
        command.Options.Add(limit);
        command.SetAction((parsed, token) =>
        {
            int? most = parsed.GetValue(limit);
            if (most is < 1 or > MaxLimit)
            {
                context.Terminal.WriteError($"ag1s: --limit is from 1 to {MaxLimit}.");
                return Task.FromResult(ExitCodes.Usage);
            }

            var request = new GitHubActivityListBody(parsed.GetValue(repository), parsed.GetValue(model), most);
            return Admin.WithHostAsync(context, start: true, async link =>
            {
                Write(context, await link.CallAsync<GitHubActivityListBody, GitHubActivityBody>(GitHubMethods.ActivityList, request, token).ConfigureAwait(false), request);
                return ExitCodes.Success;
            }, token);
        });
        command.Subcommands.Add(Clear(context));
        return command;
    }

    private static Command Clear(CliContext context)
    {
        var yes = new Option<bool>("--yes") { Description = "Clear it: the record cannot be brought back." };
        var command = new Command("clear", "Empty the record of what models did on GitHub, for every repository and model. It cannot be undone.");
        command.Options.Add(yes);
        command.SetAction((parsed, token) =>
        {
            if (!parsed.GetValue(yes))
            {
                context.Terminal.WriteError("ag1s: this empties the record of what models did on GitHub, for every repository and model, and cannot be undone. Nothing was cleared. To clear it: ag1s github activity clear --yes");
                return Task.FromResult(ExitCodes.Usage);
            }

            return Admin.WithHostAsync(context, start: true, async link =>
            {
                _ = await link.CallAsync<EmptyBody, GitHubActivityBody>(GitHubMethods.ActivityClear, new EmptyBody(), token).ConfigureAwait(false);
                context.Terminal.Write("Cleared the record of what models did on GitHub.\n");
                return ExitCodes.Success;
            }, token);
        });
        return command;
    }

    private static void Write(CliContext context, GitHubActivityBody activity, GitHubActivityListBody request)
    {
        if (activity.Entries.Count == 0)
        {
            context.Terminal.WriteError(request.Repository is null && request.Model is null
                ? "ag1s: no model has used GitHub yet, or the record was cleared."
                : "ag1s: nothing in the record matches. 'ag1s github activity' lists every entry.");
            return;
        }

        foreach (GitHubActivityEntryBody entry in activity.Entries)
        {
            string link = entry.Link is { } page ? "  " + Sanitizer.Clean(page) : string.Empty;
            context.Terminal.Write($"{When(context, entry.At)}  {Line(entry.Repository)}  {(entry.Model is { } who ? Line(who) : "unknown model")}  {Line(entry.What)}  {Line(entry.Result)}{link}\n");
        }

        context.Terminal.Write(string.Create(
            CultureInfo.InvariantCulture,
            $"{activity.Entries.Count} of {activity.Total}, newest first. The record keeps the newest {activity.Kept}; only you can clear it, with 'ag1s github activity clear'.\n"));
    }

    /// <summary>When, in this PC's time to the minute; as the Host wrote it when it is not a time.</summary>
    private static string When(CliContext context, string at) =>
        DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset moment)
            ? TimeZoneInfo.ConvertTime(moment, context.Time.LocalTimeZone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : Line(at);

    private static string Line(string text) => Sanitizer.Clean(text).ReplaceLineEndings(" ");
}
