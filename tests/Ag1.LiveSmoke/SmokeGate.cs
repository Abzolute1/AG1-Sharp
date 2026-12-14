using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Host;
using Ag1.Security.Windows.Ipc;
using Ag1.Tools.Catalog;

namespace Ag1.LiveSmoke;

/// <summary>
/// One run of the gate: checks the limits, composes the Host in this process on the gate's own data folder, checks that the key is
/// there before any request, grants a temporary workspace, runs the scenarios in order, and writes the transcript and the summary. It
/// stops at the first refusal of the budget or the request limit; the scenarios after it are not run.
/// </summary>
internal static class SmokeGate
{
    /// <summary>Exit codes: every scenario passed or was not observable; a scenario failed; the budget or request limit stopped the run or was passed; the gate refused to start.</summary>
    public const int Passed = 0, Failed = 1, OverBudget = 2, Refused = 3;

    /// <summary>The script the owner runs to store the key, as the refusal names it.</summary>
    public const string SetKeyCommand = @"powershell -NoProfile -ExecutionPolicy Bypass -File build\live\Set-LiveKey.ps1";

    /// <summary>Runs the gate; <paramref name="output"/> gets the plan and the summary.</summary>
    public static async Task<GateOutcome> RunAsync(GateSettings settings, GateRig rig, TextWriter output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(rig);
        ArgumentNullException.ThrowIfNull(output);
        if (GuardRails.Check(settings) is { } wrong)
        {
            return await RefuseAsync(output, wrong).ConfigureAwait(false);
        }

        ProviderProfile profile = GuardRails.Profile(settings);
        if (GuardRails.Check(profile, settings) is { } badProfile)
        {
            return await RefuseAsync(output, badProfile).ConfigureAwait(false);
        }

        await output.WriteLineAsync(Plan(settings, rig)).ConfigureAwait(false);
        Directory.CreateDirectory(settings.DataDirectory);
        using (FileStream? held = RunLock(settings))
        {
            if (held is null)
            {
                return await RefuseAsync(output, "another run of the gate holds " + LockPath(settings)).ConfigureAwait(false);
            }

            string run = RunDirectory(settings, rig.Time);
            using var transcript = new Transcript(Path.Combine(run, "transcript.jsonl"));
            transcript.Write(new TranscriptLine("run", Run: new RunFacts(rig.Time.GetUtcNow(), settings.Model, settings.Effort, settings.Budget, settings.MaxRequests, settings.MaxTokens, GateLimits.CeilingUsd(settings.Budget), GateLimits.PriceSource, rig.Offline, settings.Extended)));
            var budget = new TokenBudget(settings.Budget, settings.MaxRequests);
            WireGuard? guard = null;
            var providers = new ProviderComposition(profile, rig.Resolver, rig.Connector, Vault: null, [], egress => guard = new WireGuard(egress, settings, budget, transcript, rig.Time));
            (List<ScenarioResult>? results, string? refusal) = await HostedAsync(settings, rig, providers, () => guard!, transcript, run, cancellationToken).ConfigureAwait(false);
            if (results is null)
            {
                return await RefuseAsync(output, refusal ?? "the run did not start", run, transcript.Path).ConfigureAwait(false);
            }

            string? stop = guard?.BudgetStop ?? (budget.Exceeded ? Invariant($"the charges ({budget.Spent}) passed the budget ({budget.Budget})") : null);
            int exit = stop is not null ? OverBudget : results.Exists(static result => result.Verdict == Verdict.Fail) ? Failed : Passed;
            decimal cost = transcript.Exchanges.Sum(static one => one.CostUsd);
            var totals = new RunTotals(budget.Sent, transcript.Exchanges.Count(static one => one.Refused is not null), budget.Spent, budget.Budget, cost, stop, exit);
            transcript.Write(new TranscriptLine("totals", Totals: totals));
            string summary = Summary.Render(settings, rig.Offline, results, totals, transcript.Path, transcript.Exchanges);
            await File.WriteAllTextAsync(Path.Combine(run, "summary.txt"), summary, cancellationToken).ConfigureAwait(false);
            await output.WriteAsync(summary).ConfigureAwait(false);
            return new GateOutcome(exit, results, run, transcript.Path, null);
        }
    }

    /// <summary>The plan printed before anything starts: what is asked and the most it can cost.</summary>
    public static string Plan(GateSettings settings, GateRig rig)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(rig);
        string plan = Invariant($"""
            AG1 Sharp live smoke gate {(rig.Offline ? "(OFFLINE: loopback fixture server)" : "(LIVE: api.anthropic.com)")}
              model {settings.Model}, effort {settings.Effort}, no fallback to another model
              budget {settings.Budget:N0} weighted tokens, at most {settings.MaxRequests} requests, max_tokens {settings.MaxTokens:N0} each
              cost ceiling {GateLimits.Usd(GateLimits.CeilingUsd(settings.Budget))}: every weighted token priced at the output rate, {GateLimits.OutputPrice:0.00} USD per million
              prices: {GateLimits.PriceSource}
              data folder {Path.GetFullPath(settings.DataDirectory)}
            """);
        return settings.Extended ? plan + "\n" + ExtendedPlan.Lines() : plan;
    }

    /// <summary>
    /// Whether the key is stored for the gate's data folder, asked of the gate's Host as a run asks it, with no model request possible:
    /// the cheap first step after the owner ran the script. Exit 0 when it is there, <see cref="Refused"/> otherwise.
    /// </summary>
    public static async Task<int> CheckKeyAsync(GateSettings settings, GateRig rig, TextWriter output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(rig);
        ArgumentNullException.ThrowIfNull(output);
        Directory.CreateDirectory(settings.DataDirectory);
        var providers = new ProviderComposition(GuardRails.Profile(settings), rig.Resolver, rig.Connector, Vault: null, [], static _ => new NoModel());
        (string? fingerprint, string? refusal) = await WithKeyAsync(settings, rig, providers, records: null, static (_, key) => Task.FromResult<(string?, string?)>((key, null)), cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync(refusal is null ? $"The key is stored for {Path.GetFullPath(settings.DataDirectory)}: provider/anthropic, fingerprint {fingerprint}. Nothing was sent." : "The key check failed: " + refusal).ConfigureAwait(false);
        return refusal is null ? Passed : Refused;
    }

    private static Task<(List<ScenarioResult>? Results, string? Refusal)> HostedAsync(GateSettings settings, GateRig rig, ProviderComposition providers, Func<WireGuard> guard, Transcript transcript, string run, CancellationToken cancellationToken) =>
        WithKeyAsync<List<ScenarioResult>>(settings, rig, providers, Path.Combine(run, "records"), async (client, fingerprint) =>
        {
            transcript.Write(new TranscriptLine("scenario", Scenario: new ScenarioResult("key", "the key is in the vault", Verdict.Pass, [], ["provider/anthropic fingerprint " + fingerprint])));
            if (settings.Extended)
            {
                return (await ExtendedRun.RunAsync(new ScenarioContext(client, guard(), transcript, default, run), run, cancellationToken).ConfigureAwait(false), null);
            }

            string root = Directory.CreateDirectory(Path.Combine(run, "workspace")).FullName;
            await File.WriteAllTextAsync(Path.Combine(root, Scenarios.NotesFile), Scenarios.NotesBefore, cancellationToken).ConfigureAwait(false);
            WorkspaceInfoBody workspace = await client.CallAsync<WorkspaceGrantBody, WorkspaceInfoBody>(UiMethods.WorkspaceGrant, new WorkspaceGrantBody(root), cancellationToken).ConfigureAwait(false);
            try
            {
                return (await RunScenariosAsync(new ScenarioContext(client, guard(), transcript, workspace.WorkspaceId, root), cancellationToken).ConfigureAwait(false), null);
            }
            finally
            {
                await client.CallAsync<WorkspaceRefBody, EmptyBody>(UiMethods.WorkspaceRevoke, new WorkspaceRefBody(workspace.WorkspaceId), CancellationToken.None).ConfigureAwait(false);
            }
        }, cancellationToken);

    /// <summary>
    /// Composes the Host on the gate's data folder, connects the gate's client, and runs <paramref name="body"/> with the key's
    /// fingerprint once the Host says the key is stored; refuses, before anything else, when it is not.
    /// </summary>
    private static async Task<(T? Value, string? Refusal)> WithKeyAsync<T>(GateSettings settings, GateRig rig, ProviderComposition providers, string? records, Func<GateClient, string?, Task<(T?, string?)>> body, CancellationToken cancellationToken)
        where T : class
    {
        (string data, string pipe) = HostEnvironment.Locate(UserPipe.CurrentUserSid(), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), settings.DataDirectory);
        var options = new HostOptions(data, pipe, AppContext.BaseDirectory, rig.ContainedDirectory, Offline: false, "live-smoke", records) { Containers = rig.Containers ?? new Ag1.Domain.Containment.FolderContainers(data) };
        if (settings.Extended && records is not null && SmallWindowStore.Put(settings, data) is { } noProfile)
        {
            return (null, "the small-window profile of scenarios h and i was not written: " + noProfile);
        }

        try
        {
            return await HostAsync(rig, providers, data, pipe, options, body, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (settings.Extended && records is not null)
            {
                SmallWindowStore.Remove(data);
            }
        }
    }

    private static async Task<(T? Value, string? Refusal)> HostAsync<T>(GateRig rig, ProviderComposition providers, string data, string pipe, HostOptions options, Func<GateClient, string?, Task<(T?, string?)>> body, CancellationToken cancellationToken)
        where T : class
    {
        using ContainedAccess access = ContainedAccess.Grant(rig.ContainedDirectory);

        // Only a test gives web seams: then web_fetch reaches a loopback fixture; the live gate's Host uses the system's resolver and TLS.
        HostComposition? web = rig.WebConnector is { } connector ? new HostComposition(ToolCatalog.CreateDefault(), options.ToolHostPath, rig.Resolver, connector) : null;
        HostRuntime runtime;
        try
        {
            runtime = await HostRuntime.StartAsync(options, new GateVerifier(), rig.Time, web, providers, cancellationToken).ConfigureAwait(false);
        }
        catch (Ag1Exception failed)
        {
            return (null, $"the Host did not start on {data}: {failed.Code.Value}: {failed.Message} (if a Host is serving that folder, stop it: set AG1S_DATA_DIR to it and run ag1s host stop)");
        }

        await using (runtime.ConfigureAwait(false))
        {
            await using GateClient client = await GateClient.ConnectAsync(pipe, new CryptoRandomSource(), cancellationToken).ConfigureAwait(false);
            SecretStatusBody key = await client.CallAsync<SecretRefBody, SecretStatusBody>(UiMethods.SecretStatus, new SecretRefBody("provider", "anthropic"), cancellationToken).ConfigureAwait(false);
            return key.Present
                ? await body(client, key.Fingerprint8).ConfigureAwait(false)
                : (null, $"no Anthropic key is stored for the gate's data folder {data}; nothing was sent. The owner stores it in their own terminal, from the repository root: {SetKeyCommand}");
        }
    }

    private static async Task<List<ScenarioResult>> RunScenariosAsync(ScenarioContext context, CancellationToken cancellationToken)
    {
        var results = new List<ScenarioResult>();
        void Add(ScenarioResult result)
        {
            results.Add(result);
            context.Transcript.Write(new TranscriptLine("scenario", Scenario: result));
        }

        bool Stopped() => context.Guard.BudgetStop is not null;
        Add(await Scenarios.PlainAsync(context, cancellationToken).ConfigureAwait(false));
        if (Stopped())
        {
            return Rest(results, "bcdef", context.Guard.BudgetStop!);
        }

        (ScenarioResult loop, Ag1.Domain.Ids.SessionId session, IReadOnlyList<Exchange> sent) = await Scenarios.LoopAsync(context, cancellationToken).ConfigureAwait(false);
        Add(loop);
        Add(Scenarios.Continuity(sent));
        if (Stopped())
        {
            return Rest(results, "def", context.Guard.BudgetStop!);
        }

        Add(await Scenarios.SecondTurnAsync(context, session, sent, cancellationToken).ConfigureAwait(false));
        if (!Stopped())
        {
            Add(await Scenarios.ProviderErrorAsync(context, cancellationToken).ConfigureAwait(false));
        }

        if (!Stopped())
        {
            Add(await Scenarios.CancelAsync(context, cancellationToken).ConfigureAwait(false));
        }

        return Stopped() ? Rest(results, "ef", context.Guard.BudgetStop!) : results;
    }

    private static List<ScenarioResult> Rest(List<ScenarioResult> results, string ids, string why)
    {
        foreach (char id in ids.Where(id => !results.Exists(result => string.Equals(result.Id, id.ToString(), StringComparison.Ordinal))))
        {
            results.Add(ScenarioResult.NotRun(id.ToString(), "not run", "the run stopped: " + why));
        }

        return results;
    }

    private static async Task<GateOutcome> RefuseAsync(TextWriter output, string why, string? run = null, string? transcript = null)
    {
        await output.WriteLineAsync("The live smoke gate refused to run: " + why + ".").ConfigureAwait(false);
        return new GateOutcome(Refused, [], run, transcript, why);
    }

    private static string LockPath(GateSettings settings) => Path.Combine(settings.DataDirectory, "..", "gate.lock");

    private static FileStream? RunLock(GateSettings settings)
    {
        try
        {
            return new FileStream(LockPath(settings), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static string RunDirectory(GateSettings settings, TimeProvider time)
    {
        string stamp = time.GetUtcNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string path = Path.Combine(settings.RunsDirectory, stamp);
        for (int next = 2; Directory.Exists(path); next++)
        {
            path = Path.Combine(settings.RunsDirectory, stamp + "-" + next.ToString(CultureInfo.InvariantCulture));
        }

        return Directory.CreateDirectory(path).FullName;
    }

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
