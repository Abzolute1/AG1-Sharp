using Ag1.Domain.Authority;

namespace Ag1.Cli.Approvals;

/// <summary>
/// The answers of <c>--approve-script</c> (design spec P3.4 contract 10; offline only): a text file with one
/// answer per line, <c>approve</c> or <c>deny</c>, used in order. Blank lines and lines that begin with
/// <c>#</c> are skipped. An approval the script has no line for is denied.
/// </summary>
internal sealed class ApprovalScript
{
    private readonly Queue<ApprovalDecision> _answers;

    private ApprovalScript(IEnumerable<ApprovalDecision> answers) => _answers = new Queue<ApprovalDecision>(answers);

    /// <summary>Reads a script.</summary>
    /// <exception cref="FormatException">A line is neither <c>approve</c> nor <c>deny</c>.</exception>
    public static ApprovalScript Parse(string text)
    {
        var answers = new List<ApprovalDecision>();
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            answers.Add(line switch
            {
                "approve" => ApprovalDecision.Approve,
                "deny" => ApprovalDecision.Deny,
                _ => throw new FormatException($"An approval script holds the lines 'approve' and 'deny'; it holds '{line}'."),
            });
        }

        return new ApprovalScript(answers);
    }

    /// <summary>The next answer; deny when the script has run out.</summary>
    public ApprovalDecision Next() => _answers.TryDequeue(out ApprovalDecision answer) ? answer : ApprovalDecision.Deny;
}
