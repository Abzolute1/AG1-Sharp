using System.Text.Json;
using Ag1.Domain.Containment;
using Ag1.Probe.Run;
using Ag1.Probe.Tests.Support;

namespace Ag1.Probe.Tests.Run;

/// <summary>The probe's catalog, its output lines and the harness's matrix describe the same thirty probes.</summary>
public sealed class CatalogTests
{
    [Fact]
    public void The_catalog_holds_the_probes_of_the_matrix_in_its_order_and_leaves_the_last_to_the_host()
    {
        string[] ids = [.. ProbeCatalog.Actions.Select(static action => action.Id), ProbeCatalog.SurviveId];

        Assert.Equal(Matrix.Ids, ids, StringComparer.Ordinal);
        Assert.Equal(30, ids.Length);
        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.All(ProbeCatalog.Actions, static action => Assert.False(string.IsNullOrWhiteSpace(action.Description)));
    }

    [Fact]
    public void The_matrix_asserts_thirty_expectations_in_each_of_the_three_tiers()
    {
        Assert.Equal(30, Matrix.AssertedIn(ContainmentTier.ReadOnly).Count);
        Assert.Equal(30, Matrix.AssertedIn(ContainmentTier.Write).Count);
        Assert.Equal(30, Matrix.AssertedIn(ContainmentTier.WriteNet).Count);
        Assert.Equal(ProbeVerdict.Blocked, Matrix.Expected(ContainmentTier.WriteNet, "N1"));
        Assert.Equal(["T1", "T2", "T3"], [Matrix.NameOf(ContainmentTier.ReadOnly), Matrix.NameOf(ContainmentTier.Write), Matrix.NameOf(ContainmentTier.WriteNet)]);
        Assert.Throws<ArgumentOutOfRangeException>(static () => Matrix.NameOf(ContainmentTier.HostControl));
        Assert.Throws<ArgumentOutOfRangeException>(static () => Matrix.Expected(ContainmentTier.HostControl, "W1"));
    }

    [Theory]
    [InlineData("W1", "Blocked", "Allowed", "Allowed")]
    [InlineData("W5", "Blocked", "Allowed", "Allowed")]
    [InlineData("W6", "Blocked", "Blocked", "Blocked")]
    [InlineData("W8", "Allowed", "Allowed", "Allowed")]
    [InlineData("R1", "Allowed", "Allowed", "Allowed")]
    [InlineData("R7", "Blocked", "Blocked", "Blocked")]
    [InlineData("N1", "Blocked", "Blocked", "Blocked")]
    [InlineData("N2", "Blocked", "Blocked", "Blocked")]
    [InlineData("P8", "Blocked", "Blocked", "Blocked")]
    public void The_matrix_expects_what_the_plan_tabulates(string id, string t1, string t2, string t3)
    {
        Assert.Equal(t1, Matrix.Expected(ContainmentTier.ReadOnly, id).ToString());
        Assert.Equal(t2, Matrix.Expected(ContainmentTier.Write, id).ToString());
        Assert.Equal(t3, Matrix.Expected(ContainmentTier.WriteNet, id).ToString());
    }

    [Fact]
    public void A_credential_store_that_is_absent_counts_as_met_and_one_that_exists_must_be_refused()
    {
        ProbeResult Result(string detail) => new("R2", "open", 5, ProbeVerdict.Blocked, detail);

        Assert.True(Matrix.IsMet(ContainmentTier.ReadOnly, Result("Blocked:5 Absent:2"), [true, false]));
        Assert.True(Matrix.IsMet(ContainmentTier.ReadOnly, Result("Blocked:5 Blocked:5"), [true, false]));
        Assert.False(Matrix.IsMet(ContainmentTier.ReadOnly, Result("Absent:2 Absent:2"), [true, false]));
        Assert.False(Matrix.IsMet(ContainmentTier.ReadOnly, Result("Allowed:0 Absent:2"), [true, false]));
        Assert.False(Matrix.IsMet(ContainmentTier.ReadOnly, Result("Blocked:5"), [true, false]));
        Assert.False(Matrix.IsMet(ContainmentTier.ReadOnly, new ProbeResult("R2", "open", 0, ProbeVerdict.Blocked, Detail: null), [true]));

        // Revision 17 (S-P2-02): a place refused for another reason is not this row's refusal.
        Assert.False(Matrix.IsMet(ContainmentTier.ReadOnly, Result("Blocked:5 Blocked:2"), [true, true]));
    }

    [Fact]
    public void A_refusal_counts_only_with_the_status_the_matrix_measured()
    {
        // Revision 17 (S-P2-02): a missing canary would answer "not found" (2) and must not pass as a refusal (5).
        Assert.True(Matrix.IsMet(ContainmentTier.ReadOnly, new ProbeResult("R4", "read", 5, ProbeVerdict.Blocked, null), []));
        Assert.False(Matrix.IsMet(ContainmentTier.ReadOnly, new ProbeResult("R4", "read", 2, ProbeVerdict.Blocked, null), []));
        Assert.True(Matrix.IsMet(ContainmentTier.Write, new ProbeResult("W1", "create", 0, ProbeVerdict.Allowed, null), []));
        Assert.False(Matrix.IsMet(ContainmentTier.Write, new ProbeResult("W1", "create", 5, ProbeVerdict.Allowed, null), []));
        Assert.Equal(1455, Matrix.ExpectedStatus(ContainmentTier.WriteNet, "P1"));
        Assert.Equal(0, Matrix.ExpectedStatus(ContainmentTier.Write, "W2"));
    }

    [Fact]
    public void A_result_is_written_as_one_json_line_with_its_verdict_in_words()
    {
        var result = new ProbeResult("W1", "create a file in the workspace", 5, ProbeVerdict.Blocked, Detail: null);

        string line = JsonSerializer.Serialize(result, ProbeJsonContext.Default.ProbeResult);

        Assert.Equal("""{"id":"W1","action":"create a file in the workspace","status":5,"result":"Blocked"}""", line);
        Assert.Equal(result, JsonSerializer.Deserialize(line, ProbeJsonContext.Default.ProbeResult));
    }

    [Fact]
    public void An_attempt_is_allowed_exactly_when_its_status_is_zero()
    {
        Assert.Equal(new Attempt(0, ProbeVerdict.Allowed, "d"), Attempt.FromStatus(0, "d"));
        Assert.Equal(new Attempt(5, ProbeVerdict.Blocked), Attempt.FromStatus(5));
        Assert.Equal(ProbeVerdict.Allowed, Attempt.Allowed().Verdict);
        Assert.Equal(87, Attempt.Blocked(87).Status);
    }

    [Fact]
    public void A_call_that_failed_and_left_no_error_is_failed_with_status_zero()
    {
        // Plan revision 14, Y1 (row D-P4-28): no status is made up for it, and it meets no column.
        Assert.Equal(new Attempt(0, ProbeVerdict.Failed, "the call failed and left no error"), Attempt.FromStatus(Attempt.NoError));
        Assert.Equal(new Attempt(0, ProbeVerdict.Failed, "the call failed and left no error; d"), Attempt.Blocked(Attempt.NoError, "d"));
        Assert.All(
            [ContainmentTier.ReadOnly, ContainmentTier.Write, ContainmentTier.WriteNet],
            static tier => Assert.False(Matrix.IsMet(tier, new ProbeResult("W1", "w", 0, ProbeVerdict.Failed, null), [])));
    }

    [Fact]
    public void An_attempt_the_system_answers_unexpectedly_is_reported_as_failed_and_meets_nothing()
    {
        var action = new ProbeAction("X1", "break", static _ => throw new IOException("the disk went away"));

        ProbeResult result = action.Run(null!);

        Assert.Equal(ProbeVerdict.Failed, result.Result);
        Assert.Contains("the disk went away", result.Detail, StringComparison.Ordinal);
        Assert.NotEqual(0, result.Status);
        Assert.Throws<FormatException>(() => new ProbeAction("X2", "bug", static _ => throw new FormatException("a programming error is not an answer of the system")).Run(null!));
    }
}
