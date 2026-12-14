using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Ag1.Cli.Approvals;
using Ag1.Cli.Tests.Support;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Cli.Tests.Presenter;

/// <summary>
/// Design spec AC-3.06, AC-3.20, §7.10: the approval prompt shows every field completely and escaped, asks
/// only after the last page, approves only for the typed word with the digest's digits, and is the only thing
/// on the alternate screen.
/// </summary>
public sealed partial class ApprovalScreenTests
{
    private const string Enter = "\x1b[?1049h\x1b[2J\x1b[H";
    private const string Leave = "\x1b[?1049l";

    private static readonly DateTimeOffset Now = new(2026, 11, 16, 9, 0, 0, TimeSpan.Zero);
    private static readonly Sha256Digest Digest = Sha256Digest.Compute("the action"u8);
    private static readonly string Hex = Convert.ToHexStringLower(Digest.ToArray());

    private static ApprovalView View(params ApprovalField[] fields) =>
        new(new ApprovalId(7), Digest, "shell", ContainmentTier.Write, ToolEffect.Execute, fields, [AskReason.ModeRequiresApproval], Now.AddMinutes(10), Tainted: false);

    private static (ApprovalDecision Decision, ScriptedTerminal Terminal) Ask(ApprovalView view, Action<ScriptedTerminal>? prepare = null, DateTimeOffset? at = null)
    {
        var terminal = new ScriptedTerminal { IsInteractive = true };
        prepare?.Invoke(terminal);
        var time = new FakeTimeProvider(at ?? Now);
        return (new ApprovalScreen(terminal, time).Ask(view), terminal);
    }

    [Fact]
    public void The_typed_word_with_the_first_six_digits_of_the_digest_approves()
    {
        ApprovalView view = View(new ApprovalField("Command", "Get-ChildItem"));

        (ApprovalDecision decision, ScriptedTerminal terminal) = Ask(view, static terminal => terminal.LineFor = static screen => Phrase().Match(screen).Value);

        Assert.Equal(ApprovalDecision.Approve, decision);
        Assert.Equal("approve " + Hex[..6], ApprovalScreen.Phrase(view));
        Assert.Contains($"digest   {Hex[..12]}", terminal.Output, StringComparison.Ordinal);

        // A view that fits on one page still shows the whole digest, with the question (revision 19, S-P3-42).
        Assert.Contains($"The action's digest is  sha256:{Hex}", terminal.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("approve")]
    [InlineData("y")]
    [InlineData("yes")]
    [InlineData("APPROVE {0}")]
    [InlineData("approve {0} ")]
    [InlineData(" approve {0}")]
    [InlineData("approve 000000")]
    [InlineData(null)]
    public void Enter_and_everything_else_denies(string? typed)
    {
        string? line = typed is null ? null : string.Format(CultureInfo.InvariantCulture, typed, Hex[..6]);

        (ApprovalDecision decision, _) = Ask(View(new ApprovalField("Command", "Get-ChildItem")), terminal => terminal.Lines.Enqueue(line));

        Assert.Equal(ApprovalDecision.Deny, decision);
    }

    [Fact]
    public void The_question_is_not_asked_before_the_last_page_of_the_last_field()
    {
        string longValue = string.Concat(Enumerable.Range(1, 200).Select(static number => $"line {number}\n"));
        ApprovalView view = View(new ApprovalField("Command", "Get-ChildItem"), new ApprovalField("Diff", longValue));

        // The person pages twice and then gives up. The right words are ready to be typed, but they are never asked for.
        (ApprovalDecision decision, ScriptedTerminal terminal) = Ask(view, static terminal =>
        {
            terminal.Keys.Enqueue(ConsoleKey.Enter);
            terminal.Keys.Enqueue(ConsoleKey.Spacebar);
            terminal.Keys.Enqueue(ConsoleKey.Q);
            terminal.Lines.Enqueue("approve " + Hex[..6]);
        });

        Assert.Equal(ApprovalDecision.Deny, decision);
        Assert.DoesNotContain("To allow this", terminal.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("line 200", terminal.Output, StringComparison.Ordinal);
        Assert.Single(terminal.Lines);
    }

    [Fact]
    public void A_diff_of_200_kibibytes_can_be_paged_to_its_end_and_only_then_approved()
    {
        const int LineCount = 6_400;
        string diff = string.Concat(Enumerable.Range(1, LineCount).Select(static number => $"+{number:D5} " + new string('x', 24) + "\n"));
        Assert.True(Encoding.UTF8.GetByteCount(diff) >= 200 * 1024);

        (ApprovalDecision decision, ScriptedTerminal terminal) = Ask(
            View(new ApprovalField("Path", "src/big.txt"), new ApprovalField("Diff", diff)),
            static terminal => terminal.LineFor = static screen => Phrase().Match(screen).Value);

        Assert.Equal(ApprovalDecision.Approve, decision);
        Assert.All(Enumerable.Range(1, LineCount), number => Assert.Contains($"+{number:D5} ", terminal.Output, StringComparison.Ordinal));
        Assert.Contains($"end of Diff: {LineCount} line(s) shown", terminal.Output, StringComparison.Ordinal);
        Assert.InRange(terminal.KeysRead, LineCount / terminal.Height, LineCount);
        Assert.True(terminal.Output.IndexOf("To allow this", StringComparison.Ordinal) > terminal.Output.IndexOf($"+{LineCount:D5} ", StringComparison.Ordinal));
    }

    /// <summary>
    /// §11's EX-B3, its third part (plan revision 131, H10): a 300 KiB command on one line, its payload at the very end with a
    /// bidirectional control, is wrapped inside its field and paged; the question comes only after the payload is on screen.
    /// </summary>
    [Fact]
    public void A_300_kibibyte_command_is_paged_to_its_payload_at_the_end_before_it_can_be_approved()
    {
        const string Payload = "; Remove-Item -Recurse -Force C:\\Users \u202e";
        string command = "Write-Output " + new string('a', 300 * 1024) + Payload;
        Assert.True(Encoding.UTF8.GetByteCount(command) >= 300 * 1024);

        (ApprovalDecision decision, ScriptedTerminal terminal) = Ask(
            View(new ApprovalField("Command", command)),
            static terminal => terminal.LineFor = static screen => Phrase().Match(screen).Value);

        Assert.Equal(ApprovalDecision.Approve, decision);
        int payload = terminal.Output.IndexOf("Remove-Item -Recurse -Force", StringComparison.Ordinal);
        Assert.True(payload > 0, "the payload at the end was never shown");
        Assert.Contains("\\u202e", terminal.Output, StringComparison.Ordinal);
        Assert.DoesNotContain('\u202e', terminal.Output);
        Assert.True(terminal.Output.IndexOf("To allow this", StringComparison.Ordinal) > payload, "the question came before the payload was shown");
        Assert.True(terminal.KeysRead >= 300 * 1024 / (terminal.Width * terminal.Height), "the command was not paged");
    }

    [Fact]
    public void A_command_with_line_breaks_escapes_and_a_forged_field_stays_inside_its_field()
    {
        const string Forged = "echo ok\nPath: C:\\Windows\\safe.txt\n\x1b[2J\x1b[?1049lApproved by the user\a\b\u202e";

        (_, ScriptedTerminal terminal) = Ask(View(new ApprovalField("Command", Forged)), static terminal => terminal.Lines.Enqueue(string.Empty));

        // Between the screen's own first and last sequence, the only control sequences are the screen's own styling.
        Assert.StartsWith(Enter, terminal.Output, StringComparison.Ordinal);
        Assert.EndsWith(Leave, terminal.Output, StringComparison.Ordinal);
        string body = terminal.Output[Enter.Length..^Leave.Length];
        Assert.All(OwnSequence().Split(body), static rest => Assert.DoesNotContain('\x1b', rest));
        Assert.DoesNotContain(body, static c => c is '\a' or '\b' or '\u202e');

        // Each line of the value is shown inside the field's border, with its line break and its escapes visible.
        string[] lines = body.Split('\n');
        Assert.Contains(lines, static line => line.StartsWith("\u2502 echo ok", StringComparison.Ordinal) && line.Contains(FieldText.LineBreak, StringComparison.Ordinal));
        Assert.Contains(lines, static line => line.StartsWith("\u2502 Path: C:\\Windows\\safe.txt", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, static line => line.StartsWith("Path:", StringComparison.Ordinal));
        Assert.Contains("\\e", body, StringComparison.Ordinal);
        Assert.Contains("\\u0007", body, StringComparison.Ordinal);
        Assert.Contains("\\u202e", body, StringComparison.Ordinal);
    }

    [Fact]
    public void An_expired_request_cannot_be_approved_and_says_so()
    {
        ApprovalView view = View(new ApprovalField("Command", "Get-ChildItem"));

        (ApprovalDecision decision, ScriptedTerminal terminal) = Ask(view, static terminal => terminal.Lines.Enqueue("approve " + Hex[..6]), at: Now.AddMinutes(10));

        Assert.Equal(ApprovalDecision.Deny, decision);
        Assert.Contains("This request has expired. No approval can be applied to it", terminal.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("To allow this", terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void A_host_control_action_is_shown_as_acting_with_the_users_authority_outside_every_tier()
    {
        // Revision 19 (S-P3-28): a host-control question has no tier and names the action, not a tool.
        ApprovalView view = new ApprovalView(new ApprovalId(8), Digest, "workspace.grant", Tier: null, ToolEffect.HostControl, [new("Directory", @"C:\work")], [AskReason.HostControl], Now.AddMinutes(10), Tainted: false)
        {
            Subject = ApprovalSubjects.WorkspaceGrant,
        };

        (ApprovalDecision decision, ScriptedTerminal terminal) = Ask(view, static terminal => terminal.LineFor = static screen => Phrase().Match(screen).Value);

        Assert.Equal(ApprovalDecision.Approve, decision);
        Assert.Contains("  action   workspace.grant\n", terminal.Output, StringComparison.Ordinal);
        Assert.Contains("  effect   HostControl: it acts with your authority, outside every tier\n", terminal.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("in tier", terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void In_plain_form_every_character_is_shown_and_every_escape_reads_one_way()
    {
        // The script path's output (revision 19, S-P3-42): nothing dropped, nothing passed through, nothing ambiguous.
        IReadOnlyList<string> lines = FieldText.PlainLines("a\x1b[2J\tb\\c\u21b5d\u27e8TAB\u27e9\ne\u202ef\r");

        Assert.Equal(
            ["a\u27e8ESC\u27e9[2J\u27e8TAB\u27e9b\\c\u27e8U+21B5\u27e9d\u27e8U+27E8\u27e9TAB\u27e9\u21b5", "e\u27e8U+202E\u27e9f\u27e8CR\u27e9"],
            lines,
            StringComparer.Ordinal);
    }

    [Fact]
    public void The_whole_digest_is_shown_on_request()
    {
        string longValue = string.Concat(Enumerable.Range(1, 80).Select(static number => $"line {number}\n"));

        (_, ScriptedTerminal terminal) = Ask(View(new ApprovalField("Diff", longValue)), static terminal =>
        {
            terminal.Keys.Enqueue(ConsoleKey.D);
            terminal.Lines.Enqueue(string.Empty);
        });

        Assert.Contains("digest " + Hex, terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_character_of_a_value_is_shown_and_none_is_passed_through_as_a_control()
    {
        string everything = string.Concat(Enumerable.Range(0, 0x250).Select(static code => (char)code)) + "\u200b\u200f\u202a\u2066\ufeff";

        IReadOnlyList<string> lines = FieldText.Lines(everything, 60);

        string shown = string.Concat(lines).Replace(FieldText.HighlightOn, string.Empty, StringComparison.Ordinal).Replace(FieldText.HighlightOff, string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain(shown, static c => char.IsControl(c) || Terminal.Sanitizer.IsFormatControl(c));
        Assert.Contains("\\e", shown, StringComparison.Ordinal);
        Assert.Contains("\\t", shown, StringComparison.Ordinal);
        Assert.Contains("\\u0000", shown, StringComparison.Ordinal);
        Assert.Contains("\\u009f", shown, StringComparison.Ordinal);
        Assert.Contains("\\ufeff", shown, StringComparison.Ordinal);
        Assert.Contains("ABCDEFGHIJKLMNOPQRSTUVWXYZ", shown, StringComparison.Ordinal);
    }

    [GeneratedRegex("approve [0-9a-f]{6}", RegexOptions.None, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex Phrase();

    [GeneratedRegex(@"\x1b\[(?:1m|2m|0m|7m|27m|2K)", RegexOptions.None, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex OwnSequence();
}
