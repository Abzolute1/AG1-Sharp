using System.Text;
using Ag1.Domain.Errors;
using Ag1.Providers;

namespace Ag1.Kernel.Tests.Context.Audit;

/// <summary>
/// Audit of 2026-12-02, context virtualization: a context-length rejection is recognised as one. Anthropic answers a
/// prompt longer than the window with HTTP 400 and the type <c>invalid_request_error</c>, the type of every other bad
/// request; the recovery of R7 after a provider overflow (§7.12.3, TurnRunner) runs only for the Capacity class.
/// </summary>
public sealed class OverflowAuditTests
{
    [Fact]
    public void An_Anthropic_prompt_longer_than_the_window_is_a_capacity_failure()
    {
        byte[] body = Encoding.UTF8.GetBytes("""{"type":"error","error":{"type":"invalid_request_error","message":"prompt is too long: 1048577 tokens > 1000000 maximum"}}""");

        ErrorCode code = ProviderErrors.Classify(400, ProviderErrors.TypeOf(body));

        Assert.Equal(ErrorClass.Capacity, code.Class);
    }
}
