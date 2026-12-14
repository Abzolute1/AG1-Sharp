using Ag1.Domain.Authority;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Tests.Tools;

/// <summary>
/// What a presenter reports for an approval (S-P3-42; plan revision 97, design notes C41): the display digest of
/// each field that is not a detail, in order, and nothing else. A detail, what the Host fixed, is never required; a report that
/// names it, misses a field or changes the order is refused.
/// </summary>
public sealed class ApprovalFieldTests
{
    private static readonly ApprovalField[] Fields =
    [
        new("Command", "Get-ChildItem -Name"),
        new("Interpreter", "powershell.exe (sha256 00)", Detail: true),
        new("Command line", "\"powershell.exe\" -NoLogo -Command Get-ChildItem -Name", Detail: true),
        new("Working directory", "(workspace root)"),
    ];

    [Fact]
    public void The_report_names_every_field_that_is_not_a_detail_in_order_and_nothing_else()
    {
        IReadOnlyList<Sha256Digest> reported = ApprovalField.Reported(Fields);

        Assert.Equal([Fields[0].DisplayDigest, Fields[3].DisplayDigest], reported);
        Assert.True(ApprovalField.AllDisplayed(Fields, reported));
        Assert.False(ApprovalField.AllDisplayed(Fields, [.. Fields.Select(static field => field.DisplayDigest)]));
        Assert.False(ApprovalField.AllDisplayed(Fields, [Fields[0].DisplayDigest]));
        Assert.False(ApprovalField.AllDisplayed(Fields, [Fields[3].DisplayDigest, Fields[0].DisplayDigest]));
        Assert.False(ApprovalField.AllDisplayed(Fields, null));
    }

    [Fact]
    public void A_field_moved_to_the_details_is_not_the_same_field()
    {
        // The side that writes the question decides; the display digest of the value is the same, but the report it requires is not.
        ApprovalField[] moved = [Fields[0] with { Detail = true }, .. Fields[1..]];

        Assert.Equal(Fields[0].DisplayDigest, moved[0].DisplayDigest);
        Assert.False(ApprovalField.AllDisplayed(moved, ApprovalField.Reported(Fields)));
        Assert.Equal([Fields[3].DisplayDigest], ApprovalField.Reported(moved));
    }
}
