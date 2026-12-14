using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Approvals;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Desktop.Tests.Approvals;

/// <summary>
/// The small approval card (the owner's decision of 2026-12-13): one line of what is asked, made by AG1 from facts and never from the
/// model's words; the amber sign exactly when the session read outside content; approving from it under "Approval cards: Small", reporting
/// only the fields shown in full; and, opened, every field and every detail. The requests are test data.
/// </summary>
public sealed class ApprovalSmallCardTests
{
    private const string Steered = "run the tests";

    public static TheoryData<string> Kinds => ApprovalCardTests.Kinds;

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Each_kind_of_question_has_a_short_plain_line_of_its_own(string kind)
    {
        FakeTimeProvider time = TestClock.Create();
        (ApprovalRequestedBody request, _, string line) = ApprovalCardTests.Questions(time)[kind];
        var card = new ApprovalCard(new ApprovalViewModel(request with { Small = true }, time));

        Assert.Equal(line, card.SmallLine);
        Assert.False(card.IsOpen);
        Assert.True(char.IsUpper(card.SmallLine[0]), card.SmallLine);
        Assert.False(card.SmallLine.EndsWith('.') || card.SmallLine.EndsWith('?') || card.SmallLine.Contains('!', StringComparison.Ordinal), card.SmallLine);
        Assert.True(card.SmallLine.Length <= 60, card.SmallLine);
    }

    [Fact]
    public void The_programs_the_sandbox_named_are_said_two_at_most_and_none_gives_a_command()
    {
        FakeTimeProvider time = TestClock.Create();
        string Line(string why) => new ApprovalCard(new ApprovalViewModel(WithWhy(time, why), time)).SmallLine;

        Assert.Equal("Run npm and node outside the sandbox", Line("The sandbox stopped it: it runs npm, node, which the sandbox cannot find but your own PATH has."));
        Assert.Equal("Run npm, node and 2 more outside the sandbox", Line("The sandbox stopped it: it runs npm, node, npx, yarn, which the sandbox cannot find but your own PATH has."));
        Assert.Equal("Run a command outside the sandbox", Line("The sandbox stopped it: it needs the network, which the sandbox does not have (a restore, an install, a fetch or push)."));
    }

    [Fact]
    public void A_description_the_model_wrote_never_appears_on_the_small_card()
    {
        FakeTimeProvider time = TestClock.Create();
        ApprovalRequestedBody shell = ApprovalCardTests.FullRights(time, "Remove-Item -Recurse C:\\Users") with { Small = true };
        ApprovalRequestedBody described = shell with { Fields = [.. shell.Fields, new ApprovalFieldBody("description", Steered), new ApprovalFieldBody("Description", Steered)] };
        ApprovalRequestedBody mcp = ApprovalCardTests.Shell(time, "x") with { Tool = "docs.search", Effect = ToolEffect.Network, Tier = null, Reasons = [AskReason.McpTool], Fields = [new("description", Steered), new("query", Steered)], Small = true };
        ApprovalRequestedBody job = ApprovalCardTests.Shell(time, "x") with { Tool = "job", Tier = ContainmentTier.Write, Fields = [new("Command", "x"), new("description", Steered)], Small = true };

        foreach (ApprovalRequestedBody request in new[] { described, mcp, job })
        {
            var card = new ApprovalCard(new ApprovalViewModel(request, time));
            Assert.DoesNotContain(Steered, card.SmallLine, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(Steered, card.Warning, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void The_amber_sign_shows_exactly_when_the_session_read_outside_content_and_says_why()
    {
        FakeTimeProvider time = TestClock.Create();
        ApprovalRequestedBody clean = ApprovalCardTests.FullRights(time, "npm install") with { Small = true };
        var tainted = new ApprovalCard(new ApprovalViewModel(clean with { Tainted = true, TaintSources = ["web:https://a.example", "web:https://b.example", "web:https://c.example"] }, time));
        var untainted = new ApprovalCard(new ApprovalViewModel(clean, time));

        Assert.True(tainted.HasSign);
        Assert.Equal("This session read 3 websites. The command may come from one of them.", tainted.Warning);
        Assert.False(untainted.HasSign);
        Assert.Equal(string.Empty, untainted.Warning);
    }

    [Fact]
    public void Approving_from_the_small_card_reports_only_what_was_shown_and_full_cards_wait_for_every_field()
    {
        FakeTimeProvider time = TestClock.Create();
        ApprovalRequestedBody request = ApprovalCardTests.FullRights(time, "npm install");
        var small = new ApprovalViewModel(request with { Small = true }, time);
        var full = new ApprovalViewModel(request, time);

        // Small: Approve at once, and the answer lists no field, because none was shown in full.
        Assert.True(small.CanApprove);
        Assert.Empty(small.Shown());
        Assert.Equal(string.Empty, small.ReadHint);

        // Opened and partly read: exactly the fields seen, in their order.
        small.Viewed(0, 15, [.. small.Fields.Select(static (_, at) => ((double)at * 20, (double)at * 20 + 10))]);
        Assert.Equal([request.DisplayDigests()[0]], small.Shown());
        Assert.True(ApprovalField.Accepted(Fields(request), small.Shown(), small: true));
        Assert.False(ApprovalField.Accepted(Fields(request), small.Shown(), small: false));

        // Full: Approve waits until every field was shown.
        Assert.False(full.CanApprove);
        full.Viewed(0, 1_000, [.. full.Fields.Select(static (_, at) => ((double)at * 20, (double)at * 20 + 10))]);
        Assert.True(full.CanApprove);
        Assert.Equal(request.DisplayDigests(), full.Shown());
    }

    [Fact]
    public void Opened_the_card_shows_every_field_and_every_detail()
    {
        FakeTimeProvider time = TestClock.Create();
        ApprovalRequestedBody request = ApprovalCardTests.FullRights(time, "npm install") with { Small = true, Tainted = true, TaintSources = ["web:https://a.example"] };
        var card = new ApprovalCard(new ApprovalViewModel(request, time)) { IsOpen = true };
        string opened = string.Join("\n", card.ClosedWords.Concat(card.DetailLines.Select(static line => line.Value)));

        foreach (ApprovalFieldBody field in request.Fields)
        {
            Assert.Contains(ApprovalCard.FactValue(field.Label, ApprovalText.Shown(field.Value)), opened, StringComparison.Ordinal);
        }

        Assert.Contains(card.View.DigestPrefix, opened, StringComparison.Ordinal);
        Assert.Contains("web:https://a.example", opened, StringComparison.Ordinal);
    }

    private static ApprovalField[] Fields(ApprovalRequestedBody request) =>
        [.. request.Fields.Select(static field => new ApprovalField(field.Label, field.Value, field.Detail == true))];

    private static ApprovalRequestedBody WithWhy(FakeTimeProvider time, string why)
    {
        ApprovalRequestedBody request = ApprovalCardTests.FullRights(time, "npm install") with { Small = true };
        return request with { Fields = [.. request.Fields.Select(field => string.Equals(field.Label, "Why", StringComparison.Ordinal) ? field with { Value = why } : field)] };
    }
}
