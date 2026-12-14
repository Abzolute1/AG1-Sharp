using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context.Working;

namespace Ag1.Kernel.Tests.Context.Properties;

/// <summary>
/// Long sessions as real ones go, without a model (the owner's failed turns of 2026-12-13 were caught by a long real run and no suite): user
/// tasks; reads of skills, one, several in one answer, the same one again; small and large tool results; failed tool calls; failed turns,
/// before and after their request left; compactions; and the session closed and opened again as the Host opens it, at intervals. Small windows
/// make the compiler prune, archive and keep skills in view again and again. Every request is checked by <see cref="LongSessionDriver"/>;
/// a failure names the seed, the window, the wire and the round, and the same seed plays the same session.
/// </summary>
public sealed class LongSessionSoakTests
{
    /// <summary>The requests each session runs to, at least.</summary>
    private const int RoundsPerSession = 70;

    private static readonly string[] SkillNames = ["code-to-video", "release-notes", "film-cut"];

    public static TheoryData<int, int, ProviderProtocol> Sessions { get; } = new()
    {
        { 20261213, 36_000, ProviderProtocol.OpenAiCompat },
        { 20261213, 40_000, ProviderProtocol.Anthropic },
        { 20261213, 60_000, ProviderProtocol.OpenAiCompat },
        { 7, 36_000, ProviderProtocol.Anthropic },
        { 7, 40_000, ProviderProtocol.OpenAiCompat },
        { 7, 60_000, ProviderProtocol.Anthropic },
        { 4242, 36_000, ProviderProtocol.OpenAiCompat },
        { 4242, 40_000, ProviderProtocol.OpenAiCompat },
        { 4242, 60_000, ProviderProtocol.Anthropic },
    };

    [Theory]
    [MemberData(nameof(Sessions))]
    public async Task A_long_session_with_skills_failures_and_reopening_compiles_a_sendable_request_every_round(int seed, int window, ProviderProtocol protocol)
    {
        var dice = new SessionDice(seed);
        string label = string.Create(CultureInfo.InvariantCulture, $"seed {seed}, window {window}, {protocol}");
        // A working memory by seed: Auto, as the Host sets it; a fixed mode; none, the profile's own budget.
        WorkingSetting? working = (seed % 3) switch { 0 => WorkingSetting.Auto, 1 => new WorkingSetting(WorkingMode.Lean), _ => null };
        var driver = new LongSessionDriver(new Simulation(Simulation.OptionsFor(window, 8_192, protocol) with { Working = working }), label + string.Create(CultureInfo.InvariantCulture, $", working {working?.Mode.ToString() ?? "none"}"));
        int turns = 0;
        int reopened = 0;
        int failed = 0;
        while (driver.Round < RoundsPerSession)
        {
            driver.Simulation.Prompt(string.Create(CultureInfo.InvariantCulture, $"Task {++turns}: ") + LongSessionDriver.Text(dice.Next(20, dice.Chance(5) ? 6_000 : 400)));
            int rounds = dice.Next(2, 10);
            for (int round = 0; round < rounds; round++)
            {
                await RoundAsync(driver, dice);
            }

            if (dice.Chance(7))
            {
                // A turn that fails where it stands: its last request compiled and lost, or sent and never answered.
                await driver.RequestAsync(send: dice.Chance(2));
                driver.Simulation.FailTurn();
                failed++;
            }
            else
            {
                await driver.FinishAsync();
                driver.Simulation.EndTurn();
            }

            if (dice.Chance(10))
            {
                driver.Simulation.Compact(dice.Next(2_000, window / 4));
            }

            if (dice.Chance(3) || turns % 5 == 0)
            {
                await driver.ReopenAsync();
                reopened++;
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{driver.Label}: {driver.Round} rounds, {turns} turns, {reopened} reopenings, {failed} failed turns, {driver.SkillsKept} requests with skills kept, {driver.Unsent} not sent"));
        Assert.True(reopened > 0, label + ": the session was never reopened");
        Assert.True(window > 40_000 || driver.SkillsKept > 0, label + ": a small window never kept a skill in view after a marker");
    }

    /// <summary>One request and its answer, as a session's rounds go.</summary>
    private static async Task RoundAsync(LongSessionDriver driver, SessionDice dice)
    {
        // Now and then a tool runs longer than a hosted cache lives, which the scheduler decides by.
        driver.Simulation.Advance(TimeSpan.FromSeconds(dice.Chance(9) ? 400 : dice.Next(1, 60)));
        if (await driver.RequestAsync() is null)
        {
            return;
        }

        switch (dice.Next(0, 10))
        {
            case 0:
                driver.Answer(Skill(dice));
                break;
            case 1:
                // Several calls in one answer: skills and files, the same skill now and then twice.
                driver.Answer([.. Enumerable.Range(0, dice.Next(2, 4)).Select(_ => dice.Chance(2) ? Skill(dice) : File(dice, dice.Next(100, 4_000), error: false))]);
                break;
            case 2:
                driver.Answer(File(dice, dice.Next(20_000, 70_000), error: false));
                break;
            case 3:
                driver.Answer(File(dice, dice.Next(50, 400), error: true));
                break;
            default:
                driver.Answer(File(dice, dice.Next(200, 7_000), error: false));
                break;
        }
    }

    private static (string Path, string Content, bool Error) Skill(SessionDice dice)
    {
        string name = SkillNames[dice.Next(0, SkillNames.Length)];
        return ("skill:" + name, Compiler.Branches.SkillFrameOf(name, dice.Next(800, 4_000)), false);
    }

    private static (string Path, string Content, bool Error) File(SessionDice dice, int units, bool error) =>
        (string.Create(CultureInfo.InvariantCulture, $"src/file{dice.Next(0, 40)}.txt"), error ? "The file was not found." : dice.Text(units), error);
}
