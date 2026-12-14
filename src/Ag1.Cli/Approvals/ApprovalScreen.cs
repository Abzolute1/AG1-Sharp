using System.Globalization;
using Ag1.Cli.Terminal;
using Ag1.Domain.Authority;

namespace Ag1.Cli.Approvals;

/// <summary>
/// The approval prompt of the command line (design spec §7.10, P3.4 contract 3). It takes the terminal's
/// alternate screen, which only the client itself ever switches to, and shows every field of the action in
/// full, a page at a time. The question is asked only after the last page of the last field. The one answer
/// that approves is the word <c>approve</c> followed by the first six hex digits of the action's digest, typed
/// out; Enter alone, any other text, <c>q</c>, Escape, the end of input and an expired request all deny.
/// </summary>
internal sealed class ApprovalScreen
{
    private const string EnterAlternateScreen = "\x1b[?1049h\x1b[2J\x1b[H";
    private const string LeaveAlternateScreen = "\x1b[?1049l";
    private const string Bold = "\x1b[1m";
    private const string Dim = "\x1b[2m";
    private const string Reset = "\x1b[0m";
    private const int ReservedRows = 3;

    private readonly ITerminal _terminal;
    private readonly TimeProvider _time;
    private int _rows;
    private CancellationToken _withdrawn;

    public ApprovalScreen(ITerminal terminal, TimeProvider time)
    {
        _terminal = terminal;
        _time = time;
    }

    /// <summary>The word a person types to approve an action with this digest.</summary>
    public static string Phrase(ApprovalView view) => "approve " + Hex(view)[..6];

    /// <summary>Shows the action and returns the person's decision.</summary>
    public ApprovalDecision Ask(ApprovalView view) => Ask(view, CancellationToken.None) ?? ApprovalDecision.Deny;

    /// <summary>
    /// Shows the action and returns the person's decision; null when the question was withdrawn while it was
    /// shown (<paramref name="withdrawn"/> cancelled; revision 19, S-P3-24), which ends the screen.
    /// </summary>
    public ApprovalDecision? Ask(ApprovalView view, CancellationToken withdrawn)
    {
        _withdrawn = withdrawn;
        _terminal.Write(EnterAlternateScreen);
        try
        {
            ShowHeader(view);
            foreach (ApprovalField field in view.Fields)
            {
                if (!ShowField(field, view))
                {
                    return withdrawn.IsCancellationRequested ? null : ApprovalDecision.Deny;
                }
            }

            ApprovalDecision decided = Decide(view);
            return withdrawn.IsCancellationRequested ? null : decided;
        }
        finally
        {
            _terminal.Write(LeaveAlternateScreen);
            _withdrawn = CancellationToken.None;
        }
    }

    private static string Hex(ApprovalView view) => Convert.ToHexStringLower(view.ActionDigest.ToArray());

    private void Line(string text)
    {
        _terminal.Write(text + "\n");
        _rows++;
    }

    private void ShowHeader(ApprovalView view)
    {
        Line($"{Bold}AG1 Sharp asks for your approval{Reset}");
        if (view.Tier is { } tier)
        {
            Line($"  tool     {view.Tool}");
            Line($"  effect   {view.Effect}, in tier {tier}");
        }
        else
        {
            // A host-control action (revision 19, S-P3-28).
            Line($"  action   {view.Tool}");
            Line($"  effect   {view.Effect}: it acts with your authority, outside every tier");
        }

        Line($"  asked    {string.Join(", ", view.Reasons)}{(view.Tainted ? "  (this session has read content from outside the workspace)" : string.Empty)}");
        Line($"  digest   {Hex(view)[..12]}   {Dim}(all of it is shown with the question; d shows it at a page break){Reset}");
        Line($"  expires  {view.ExpiresUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture)}");
        Line(string.Empty);
    }

    /// <summary>Shows one field to its end. False when the person gave up before the end, which denies.</summary>
    private bool ShowField(ApprovalField field, ApprovalView view)
    {
        int width = Math.Max(20, _terminal.Width - 4);
        IReadOnlyList<string> lines = FieldText.Lines(field.Value, width);
        Line($"\u250c\u2500 {Sanitizer.Clean(field.Label)} " + new string('\u2500', Math.Max(0, width - field.Label.Length - 2)));
        for (int at = 0; at < lines.Count; at++)
        {
            if (_rows >= Math.Max(4, _terminal.Height - ReservedRows) && !NextPage(lines.Count - at, view))
            {
                return false;
            }

            Line("\u2502 " + lines[at]);
        }

        Line($"\u2514\u2500 end of {Sanitizer.Clean(field.Label)}: {lines.Count.ToString(CultureInfo.InvariantCulture)} line(s) shown");
        return true;
    }

    /// <summary>Waits for the person to ask for the next page. Enter and Space page; they never approve.</summary>
    private bool NextPage(int linesLeft, ApprovalView view)
    {
        _terminal.Write($"{Dim}-- {linesLeft.ToString(CultureInfo.InvariantCulture)} more line(s): Space or Enter for the next page, d for the digest, q to deny --{Reset}");
        while (true)
        {
            if (_terminal.ReadKey(_withdrawn) is not { } key || key.Key is ConsoleKey.Q or ConsoleKey.Escape)
            {
                return false;
            }

            if (key.Key == ConsoleKey.D)
            {
                _terminal.Write($"\n   digest {Hex(view)}\n");
            }
            else if (key.Key is ConsoleKey.Spacebar or ConsoleKey.Enter)
            {
                _terminal.Write("\r\x1b[2K");
                _rows = 0;
                return true;
            }
        }
    }

    /// <summary>Every field has been shown to its end; only now is the question asked.</summary>
    private ApprovalDecision Decide(ApprovalView view)
    {
        Line(string.Empty);
        if (_time.GetUtcNow() >= view.ExpiresUtc)
        {
            Line("This request has expired. No approval can be applied to it; the action will not run.");
            return ApprovalDecision.Deny;
        }

        // The whole digest, whatever the length of the view (revision 19, S-P3-42).
        Line($"The action's digest is  sha256:{Hex(view)}");
        Line($"To allow this, type  {Bold}{Phrase(view)}{Reset}  and press Enter. Anything else denies it.");
        _terminal.Write("> ");
        string? typed = _terminal.ReadLine(_withdrawn);
        bool approved = string.Equals(typed, Phrase(view), StringComparison.Ordinal) && _time.GetUtcNow() < view.ExpiresUtc;
        return approved ? ApprovalDecision.Approve : ApprovalDecision.Deny;
    }
}
