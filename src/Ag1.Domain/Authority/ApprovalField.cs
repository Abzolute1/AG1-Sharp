using System.Text;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Authority;

/// <summary>One labelled value of an action shown to an approver. The value is always shown whole (design spec §7.10).</summary>
/// <param name="Label">What the value is, for example <c>Command</c>. Written by the harness, never by the model.</param>
/// <param name="Value">The complete value. It may be model-supplied text and is rendered escaped.</param>
/// <param name="Detail">
/// Whether it is what the Host fixed rather than what the model supplied or the owner is asked about (plan revision 97, C41): shown
/// complete under Details and not read before Approve. Only the side that writes the question sets it; never for T4's arguments.
/// </param>
public sealed record ApprovalField(string Label, string Value, bool Detail = false)
{
    /// <summary>
    /// What a presenter reports for this field once it has shown all of it (revision 19, S-P3-42): the SHA-256 of
    /// the label, a line feed and the value, in UTF-8, as the presenter received them.
    /// </summary>
    public Sha256Digest DisplayDigest => Sha256Digest.Compute(Encoding.UTF8.GetBytes(Label + "\n" + Value));

    /// <summary>
    /// Whether <paramref name="displayed"/> reports every field of <paramref name="fields"/> that is not a detail, in order, as shown in
    /// full, and nothing else (plan revision 97, C41).
    /// </summary>
    public static bool AllDisplayed(IReadOnlyList<ApprovalField> fields, IReadOnlyList<Sha256Digest>? displayed) =>
        displayed is not null && Reported(fields).SequenceEqual(displayed);

    /// <summary>
    /// Whether an approval's <paramref name="displayed"/> is accepted (the owner's decision of 2026-12-13): with <paramref name="small"/>
    /// off, every field that is not a detail shown in full, as <see cref="AllDisplayed"/> says; with it on, any truthful account of what was
    /// shown: a list, possibly empty, of display digests of fields that are not details, each at most once and in the fields' order, and
    /// nothing else. A list that names what the question did not hold is refused either way.
    /// </summary>
    public static bool Accepted(IReadOnlyList<ApprovalField> fields, IReadOnlyList<Sha256Digest>? displayed, bool small)
    {
        if (!small || displayed is null)
        {
            return AllDisplayed(fields, displayed);
        }

        IReadOnlyList<Sha256Digest> reported = Reported(fields);
        int at = 0;
        foreach (Sha256Digest shown in displayed)
        {
            while (at < reported.Count && reported[at] != shown)
            {
                at++;
            }

            if (at == reported.Count)
            {
                return false;
            }

            at++;
        }

        return true;
    }

    /// <summary>Whether <paramref name="displayed"/> accounts for fewer fields than the question had: an approval from the small card.</summary>
    public static bool FromSmallCard(IReadOnlyList<ApprovalField> fields, IReadOnlyList<Sha256Digest>? displayed) => !AllDisplayed(fields, displayed);

    /// <summary>What a presenter reports once it has shown <paramref name="fields"/>: the display digest of each that is not a detail, in order.</summary>
    public static IReadOnlyList<Sha256Digest> Reported(IEnumerable<ApprovalField> fields) =>
        [.. fields.Where(static field => !field.Detail).Select(static field => field.DisplayDigest)];
}
