using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context;

namespace Ag1.Kernel.Tests.Context.Properties;

/// <summary>
/// A session that reached the state in which the compiler keeps a skill in view in a message of its own (the owner's failed turns of
/// 2026-12-13), closed and opened again from its record as the Host opens it, and going on for several rounds: after a turn that ended, after
/// one that failed right there, opened more than once, and given a second skill after opening.
/// </summary>
public sealed class ReopenedSkillSessionTests
{
    [Fact]
    public async Task A_session_reopened_after_its_skills_were_kept_goes_on_and_keeps_them()
    {
        LongSessionDriver driver = await KeptSessionAsync("reopened after a turn");
        driver.Simulation.EndTurn();
        await driver.ReopenAsync();
        int before = driver.SkillsKept;

        for (int turn = 0; turn < 3; turn++)
        {
            driver.Simulation.Prompt($"Task {turn + 3}.");
            await RoundsAsync(driver, 5);
            driver.Simulation.EndTurn();
        }

        Assert.True(driver.SkillsKept > before, "the reopened session never kept the skill in view again");
        Assert.Contains("code-to-video", driver.LastKept, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("failed before sending")]
    [InlineData("failed after sending")]
    [InlineData("failed when the journal refused the answer")]
    public async Task A_session_reopened_right_after_a_turn_failed_where_the_skills_were_kept_goes_on(string how)
    {
        LongSessionDriver driver = await KeptSessionAsync(how);
        CompiledContext? last = await driver.RequestAsync(send: !how.EndsWith("before sending", StringComparison.Ordinal));
        Assert.NotNull(last);
        if (how.EndsWith("refused the answer", StringComparison.Ordinal))
        {
            // The turn loop takes the answer and its tail out again (TurnRunner), and the session compiles on before it is reopened.
            driver.Simulation.Assembler.AddAnswer(last.Compiled.TurnId, new AssistantMessage([new TextBlock("Lost.")]));
            driver.Simulation.Assembler.DropLast();
            Assert.NotNull(await driver.RequestAsync(send: false));
        }

        driver.Simulation.FailTurn();
        await driver.ReopenAsync();

        driver.Simulation.Prompt("Go on.");
        await RoundsAsync(driver, 6);
        driver.Simulation.EndTurn();
        Assert.Contains("code-to-video", driver.LastKept, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_session_reopened_again_and_again_goes_on()
    {
        LongSessionDriver driver = await KeptSessionAsync("reopened again and again");
        for (int time = 0; time < 4; time++)
        {
            int before = driver.SkillsKept;
            driver.Simulation.EndTurn();
            await driver.ReopenAsync();
            await driver.ReopenAsync();
            driver.Simulation.Prompt($"Task after opening {time + 1}.");
            await RoundsAsync(driver, 4);
            Assert.True(driver.SkillsKept > before, $"opening {time + 1}: the skill was not kept in view");
        }
    }

    [Fact]
    public async Task A_second_skill_read_after_reopening_is_kept_with_the_first()
    {
        LongSessionDriver driver = await KeptSessionAsync("second skill after reopening");
        driver.Simulation.EndTurn();
        await driver.ReopenAsync();

        driver.Simulation.Prompt("Write the release notes.");
        await driver.SkillRoundAsync("release-notes", 2_000);
        await RoundsAsync(driver, 3);
        driver.Simulation.EndTurn();
        await driver.ReopenAsync();

        // Archived turn after turn until the second skill too stands in the compiler's message.
        for (int turn = 0; turn < 20 && driver.LastKept?.Contains("release-notes", StringComparison.Ordinal) != true; turn++)
        {
            driver.Simulation.Prompt($"Next part {turn}.");
            await RoundsAsync(driver, 4);
            driver.Simulation.EndTurn();
        }

        Assert.Contains("release-notes", driver.LastKept, StringComparison.Ordinal);
        Assert.Contains("code-to-video", driver.LastKept, StringComparison.Ordinal);
    }

    /// <summary>A session whose last request kept its skill in view after the marker that stands for the messages that held it.</summary>
    private static async Task<LongSessionDriver> KeptSessionAsync(string label)
    {
        var driver = new LongSessionDriver(new Simulation(Simulation.OptionsFor(40_000, 8_192, ProviderProtocol.OpenAiCompat)), label);
        driver.Simulation.Prompt("First task.");
        await driver.SkillRoundAsync("code-to-video", 3_000);
        await RoundsAsync(driver, 8);
        for (int turn = 0; turn < 30 && driver.SkillsKept == 0; turn++)
        {
            driver.Simulation.EndTurn();
            driver.Simulation.Prompt($"Task {turn + 2}.");
            for (int round = 0; round < 6 && driver.SkillsKept == 0; round++)
            {
                await driver.ReadRoundAsync(6_000);
            }
        }

        Assert.True(driver.SkillsKept > 0, $"{label}: the skill was never kept in view after a marker");
        await driver.FinishAsync();
        return driver;
    }

    /// <summary><paramref name="count"/> reads, then the answer that ends the turn's work.</summary>
    private static async Task RoundsAsync(LongSessionDriver driver, int count)
    {
        for (int round = 0; round < count; round++)
        {
            await driver.ReadRoundAsync(6_000);
        }

        await driver.FinishAsync();
    }
}
