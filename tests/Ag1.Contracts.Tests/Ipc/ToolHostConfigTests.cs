using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;

namespace Ag1.Contracts.Tests.Ipc;

/// <summary>What the Host tells a tool host on its command line: the workspace to open and prove, the tier, the pinned interpreters.</summary>
public sealed class ToolHostConfigTests
{
    private static readonly WorkspaceGrant Grant = new(
        new WorkspaceId(0x77), @"C:\work\repo", VolumeSerial: 0xCAFE_F00D_0000_0001, FileId: (UInt128)0xBEEF << 64 | 0x1234, "S-1-15-3-1", "S-1-15-3-2", "ag1s.ws.x", "D:");

    private static readonly InterpreterIdentity Shell = new("powershell", @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", Sha256Digest.Compute("exe"u8), VolumeSerial: 0xCAFE_F00D_0000_0002, FileId: "000000000000beef0000000000005678", Size: 123_456);

    [Fact]
    public void A_configuration_round_trips_through_one_command_line_argument()
    {
        ToolHostConfig config = ToolHostConfig.For(Grant, ContainmentTier.Write, contained: true, [Shell]);

        string argument = config.ToArgument();
        ToolHostConfig read = ToolHostConfig.FromArgument(argument);

        Assert.DoesNotContain(' ', argument);
        Assert.DoesNotContain('"', argument);
        Assert.Equal((config.WorkspaceId, config.RootPath, config.VolumeSerial, config.FileId, config.Tier, config.Contained), (read.WorkspaceId, read.RootPath, read.VolumeSerial, read.FileId, read.Tier, read.Contained));
        Assert.Equal([Shell], read.Interpreters);
        Assert.Equal("000000000000beef0000000000001234", config.FileId);
        Assert.Contains("\"tier\":\"write\"", Encoding.UTF8.GetString(Convert.FromBase64String(argument)), StringComparison.Ordinal);
        Assert.Equal("--config", ToolHostConfig.Option);
    }

    [Fact]
    public void The_grant_it_describes_names_the_same_directory()
    {
        WorkspaceGrant grant = ToolHostConfig.For(Grant, ContainmentTier.ReadOnly, contained: false, []).ToGrant();

        Assert.Equal((Grant.WorkspaceId, Grant.RootPath, Grant.VolumeSerial, Grant.FileId), (grant.WorkspaceId, grant.RootPath, grant.VolumeSerial, grant.FileId));
        Assert.Equal((string.Empty, string.Empty), (grant.ReadSid, grant.PreGrantSddl));
    }

    [Fact]
    public void An_argument_that_is_not_a_configuration_is_refused()
    {
        ToolHostConfig good = ToolHostConfig.For(Grant, ContainmentTier.ReadOnly, contained: true, []);
        string[] bad =
        [
            "not base64 !",
            Convert.ToBase64String("null"u8),
            Convert.ToBase64String("{}"u8),
            Convert.ToBase64String("{\"tier\":\"readOnly\"}"u8),
            (good with { FileId = "xyz" }).ToArgument(),
            (good with { FileId = "beef" }).ToArgument(),
            (good with { RootPath = string.Empty }).ToArgument(),
            Convert.ToBase64String(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Convert.FromBase64String(good.ToArgument())).Replace("readOnly", "ReadOnly", StringComparison.Ordinal))),
            Convert.ToBase64String(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Convert.FromBase64String(good.ToArgument())).Replace("\"contained\":true", "\"contained\":true,\"elevated\":true", StringComparison.Ordinal))),
        ];

        Assert.All(bad, static argument => Assert.Equal(ErrorCodes.EnvelopeInvalid, Assert.Throws<FrameProtocolException>(() => ToolHostConfig.FromArgument(argument)).Code));
        Assert.Equal(ContainmentTier.ReadOnly, ToolHostConfig.FromArgument(good.ToArgument()).Tier);
    }
}
