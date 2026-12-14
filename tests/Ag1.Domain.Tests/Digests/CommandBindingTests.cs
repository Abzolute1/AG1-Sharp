using System.Security.Cryptography;
using System.Text;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;

namespace Ag1.Domain.Tests.Digests;

/// <summary>
/// The command binding (plan revision 30, rows B-P3-01 and S-P3-13): its digest is canonical JSON of the interpreter,
/// the command line, the working directory and the time limit, every part changes it, and the action digest binds it
/// for a tool that starts a process while every other action digest stays as it was.
/// </summary>
public sealed class CommandBindingTests
{
    private static readonly InterpreterIdentity Cmd = new("cmd", @"C:\Windows\System32\cmd.exe", Sha256Digest.Compute("cmd"u8), 0xcafef00d, "0000000000000000000000000000beef", 289_792);
    private static readonly CommandBinding Binding = new(Cmd, "\"C:\\Windows\\System32\\cmd.exe\" /d /s /c \"chcp 65001>nul & dir\"", WorkingDirectory: null, 60_000);

    private static readonly ActionDescriptor Action = new(
        "shell", Sha256Digest.Compute("args"u8), ContainmentTier.Write, new WorkspaceId(0xA), 4, new PolicyRevision(Sha256Digest.Compute("policy"u8)), new SessionId(0xB), new OperationId(0xC));

    [Fact]
    public void Its_digest_is_the_SHA_256_of_its_canonical_form()
    {
        string canonical = "{\"commandLine\":\"\\\"C:\\\\Windows\\\\System32\\\\cmd.exe\\\" /d /s /c \\\"chcp 65001>nul & dir\\\"\","
            + "\"interpreter\":{\"fileId\":\"0000000000000000000000000000beef\",\"path\":\"C:\\\\Windows\\\\System32\\\\cmd.exe\","
            + $"\"sha256\":\"{Cmd.Sha256}\",\"shell\":\"cmd\",\"size\":289792,\"volumeSerial\":\"00000000cafef00d\"}},\"timeoutMs\":60000}}";

        Assert.Equal(new Sha256Digest(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))), Binding.Digest);
    }

    [Fact]
    public void Every_part_of_what_is_started_changes_the_digest()
    {
        Sha256Digest shown = Binding.Digest;

        Assert.NotEqual(shown, (Binding with { CommandLine = Binding.CommandLine + " " }).Digest);
        Assert.NotEqual(shown, (Binding with { WorkingDirectory = "src" }).Digest);
        Assert.NotEqual(shown, (Binding with { TimeoutMs = 60_001 }).Digest);
        Assert.NotEqual(shown, (Binding with { Interpreter = Cmd with { Path = @"C:\Windows\SysWOW64\cmd.exe" } }).Digest);
        Assert.NotEqual(shown, (Binding with { Interpreter = Cmd with { Sha256 = Sha256Digest.Compute("other"u8) } }).Digest);
        Assert.NotEqual(shown, (Binding with { Interpreter = Cmd with { VolumeSerial = 1 } }).Digest);
        Assert.NotEqual(shown, (Binding with { Interpreter = Cmd with { FileId = new string('1', 32) } }).Digest);
        Assert.NotEqual(shown, (Binding with { Interpreter = Cmd with { Size = 1 } }).Digest);
        Assert.NotEqual(shown, (Binding with { Interpreter = Cmd with { Shell = "powershell" } }).Digest);
    }

    [Fact]
    public void The_action_digest_binds_the_command_and_is_unchanged_for_an_action_that_starts_none()
    {
        Sha256Digest without = ActionDigests.ComputeActionDigest(Action);
        Sha256Digest with = ActionDigests.ComputeActionDigest(Action with { CommandDigest = Binding.Digest });
        Sha256Digest another = ActionDigests.ComputeActionDigest(Action with { CommandDigest = (Binding with { TimeoutMs = 1_000 }).Digest });

        Assert.NotEqual(without, with);
        Assert.NotEqual(with, another);
        Assert.Equal(without, ActionDigests.ComputeActionDigest(Action with { CommandDigest = null }));
    }
}
