using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Json;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Tests.Ipc;

/// <summary>
/// <c>approval.answer</c>'s <c>unattended</c> member (2026-12-11), additive: written only with a denial from a client with nobody at it, so an
/// answer as every client sent it before is the same bytes, and such an answer, without the member, still reads.
/// </summary>
public sealed class UnattendedAnswerWireTests
{
    private static readonly ApprovalId Approval = new(0x7a11);
    private static readonly Sha256Digest Digest = Sha256Digest.Compute("plan"u8);

    [Fact]
    public void An_unattended_denial_says_so_and_any_other_answer_is_written_as_before()
    {
        string plain = JsonSerializer.Serialize(new ApprovalAnswerBody(Approval, Digest, ApprovalDecision.Deny), IpcJsonContext.Default.ApprovalAnswerBody);
        string unattended = JsonSerializer.Serialize(new ApprovalAnswerBody(Approval, Digest, ApprovalDecision.Deny, Unattended: true), IpcJsonContext.Default.ApprovalAnswerBody);

        Assert.DoesNotContain("unattended", plain, StringComparison.Ordinal);
        Assert.Equal(plain[..^1] + ",\"unattended\":true}", unattended);
        Assert.Null(JsonSerializer.Deserialize(plain, IpcJsonContext.Default.ApprovalAnswerBody)!.Unattended);
        Assert.True(JsonSerializer.Deserialize(unattended, IpcJsonContext.Default.ApprovalAnswerBody)!.Unattended);
    }
}
