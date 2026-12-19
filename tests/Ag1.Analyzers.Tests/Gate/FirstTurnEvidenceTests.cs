using Ag1.Gate.Steps;

namespace Ag1.Analyzers.Tests.Gate;

public sealed class FirstTurnEvidenceTests
{
    private const string Notes = "# Notes\n\nTally is a small calculator library.\n";

    [Fact]
    public void A_successful_turn_needs_the_exact_notes_and_all_three_results_in_any_order()
    {
        using var fixture = new GateFixture();
        string file = fixture.Write("NOTES.md", Notes);
        string[] blobs = [Result(fixture, 3), fixture.Write("shell", "{not json"), Result(fixture, 1), Result(fixture, 2)];

        Assert.Null(FirstTurnEvidence.Check(0, file, blobs));
        Assert.Contains("exited 1", FirstTurnEvidence.Check(1, file, blobs), StringComparison.Ordinal);
        fixture.Write("NOTES.md", Notes.Replace("Tally", "Other", StringComparison.Ordinal));
        Assert.Contains("NOTES.md incorrect", FirstTurnEvidence.Check(0, file, blobs), StringComparison.Ordinal);
        File.Delete(file);
        Assert.Contains("NOTES.md missing", FirstTurnEvidence.Check(0, file, blobs), StringComparison.Ordinal);
    }

    [Fact]
    public void Failures_name_the_stage_without_reprinting_paths_or_tool_content_even_if_the_file_is_correct()
    {
        using var fixture = new GateFixture();
        string file = fixture.Write("NOTES.md", Notes);
        string shell = fixture.Write("failure", """{"role":"tool-result","toolCallId":"c2","isError":true,"content":"private"}""");
        string wrong = fixture.Write("other", """{"role":"assistant","toolCallId":"c3","isError":false}""");

        Assert.Equal("ag1s run p3-first-turn exited 0. NOTES.md ok, read ok, shell failed, write missing.",
            FirstTurnEvidence.Check(0, file, [Result(fixture, 1), shell, wrong]));
    }

    [Fact]
    public void Conflicting_or_malformed_results_cannot_verify_a_tool()
    {
        using var fixture = new GateFixture();
        string file = fixture.Write("NOTES.md", Notes);
        string invalid = fixture.Write("invalid", """{"role":"tool-result","toolCallId":"c2","isError":"false"}""");
        string duplicate = fixture.Write("duplicate", """{"role":"tool-result","toolCallId":"c1","isError":true}""");

        Assert.Equal("ag1s run p3-first-turn exited 0. NOTES.md ok, read ambiguous, shell failed, write ok.",
            FirstTurnEvidence.Check(0, file, [duplicate, Result(fixture, 1), invalid, Result(fixture, 3)]));
    }

    private static string Result(GateFixture fixture, int id) =>
        fixture.Write($"result{id}", $$"""{"role":"tool-result","toolCallId":"c{{id}}","isError":false,"content":"sample"}""");
}
