using Ag1.Domain.Containment;
using Ag1.Host.ToolHosts;
using Ag1.Tools;

namespace Ag1.Host.Tests.ToolHosts;

/// <summary>
/// Audit 2026-12-02, C1: a verifier runs in a tool host of its own, in the write tier's verifiers' container, so that no
/// command or background job of the write tier can open its process and change what it reports. Every other tool runs in
/// its tier's own container.
/// </summary>
public sealed class ContainerRoleTests
{
    [Fact]
    public void A_verifier_runs_in_the_verifiers_container_and_every_other_tool_in_its_tiers()
    {
        Assert.Equal(ContainerRole.Verifier, PipeToolHostClient.RoleFor(ToolNames.Check));
        Assert.All(
            (string[])[ToolNames.Shell, ToolNames.Job, ToolNames.Read, ToolNames.Write, ToolNames.Edit, "Check", "check "],
            static tool => Assert.Equal(ContainerRole.Tier, PipeToolHostClient.RoleFor(tool)));
    }
}
