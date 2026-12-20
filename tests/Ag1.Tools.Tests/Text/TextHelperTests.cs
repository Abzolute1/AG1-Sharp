using System.Text;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Tools.Text;

namespace Ag1.Tools.Tests.Text;

/// <summary>The small text helpers the tools share.</summary>
public sealed class TextHelperTests
{
    private const string WindowsModules = "Import-Module ($PSHOME+'\\Modules\\Microsoft.PowerShell.Management'),($PSHOME+'\\Modules\\Microsoft.PowerShell.Utility') -ErrorAction Stop;";

    private const string PowerShellBootstrap =
        WindowsModules + "$null=New-PSDrive -Name ws -PSProvider FileSystem -Root ([Environment]::CurrentDirectory);Set-Location -LiteralPath 'ws:\\';[Console]::OutputEncoding=New-Object Text.UTF8Encoding $false;$PSDefaultParameterValues['Out-File:Encoding']='utf8';";

    [Fact]
    public void Valid_UTF_8_round_trips_with_and_without_a_byte_order_mark()
    {
        byte[] plain = Encoding.UTF8.GetBytes("héllo\r\n🙂");
        byte[] marked = [0xEF, 0xBB, 0xBF, .. plain];

        Assert.True(TextFile.TryDecode(plain, out string text, out TextEncoding mark));
        Assert.True(TextFile.TryDecode(marked, out string markedText, out TextEncoding markedMark));

        Assert.Equal(("héllo\r\n🙂", TextEncoding.Utf8, "héllo\r\n🙂", TextEncoding.Utf8Bom), (text, mark, markedText, markedMark));
        Assert.Equal(plain, TextFile.Encode(text, mark));
        Assert.Equal(marked, TextFile.Encode(markedText, markedMark));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UTF_16_behind_its_byte_order_mark_is_text_that_round_trips_byte_for_byte(bool bigEndian)
    {
        // As Windows PowerShell 5.1 writes a file with >: every ASCII character has a NUL byte beside it.
        byte[] content = [.. new UnicodeEncoding(bigEndian, byteOrderMark: true).GetPreamble(), .. new UnicodeEncoding(bigEndian, byteOrderMark: false).GetBytes("héllo\r\nwörld 🙂\n")];

        Assert.False(TextFile.LooksBinary(content));
        Assert.True(TextFile.TryDecode(content, out string text, out TextEncoding encoding));
        Assert.Equal(("héllo\r\nwörld 🙂\n", bigEndian ? "utf-16be with BOM" : "utf-16le with BOM"), (text, encoding.Name));
        Assert.Equal(content, TextFile.Encode(text, encoding));
        Assert.Equal("héllo\r\nwörld 🙂\n", TextFile.DecodeForDisplay(content));
    }

    [Fact]
    public void UTF_16_with_a_NUL_character_or_a_lone_surrogate_is_not_text_to_edit()
    {
        byte[] nul = [0xFF, 0xFE, 0x61, 0x00, 0x00, 0x00, 0x62, 0x00];
        byte[] lone = [0xFF, 0xFE, 0x61, 0x00, 0x00, 0xD8, 0x62, 0x00];
        byte[] odd = [0xFF, 0xFE, 0x61, 0x00, 0x62];

        Assert.True(TextFile.LooksBinary(nul));
        Assert.False(TextFile.TryDecode(lone, out _, out _));
        Assert.False(TextFile.TryDecode(odd, out _, out _));
    }

    [Fact]
    public void Bytes_that_are_not_UTF_8_are_not_decoded_for_editing_but_are_for_display()
    {
        byte[] invalid = [0x61, 0xFF, 0x62];

        Assert.False(TextFile.TryDecode(invalid, out _, out _));
        Assert.Equal("a\uFFFDb", TextFile.DecodeForDisplay(invalid));
        Assert.Equal("x", TextFile.DecodeForDisplay([0xEF, 0xBB, 0xBF, 0x78]));
    }

    [Fact]
    public void A_NUL_byte_near_the_start_marks_a_file_as_binary()
    {
        byte[] late = new byte[TextFile.ProbeBytes + 10];
        Array.Fill(late, (byte)'a');
        late[^1] = 0;

        Assert.True(TextFile.LooksBinary([0x4D, 0x5A, 0x00, 0x01]));
        Assert.False(TextFile.LooksBinary("plain text"u8));
        Assert.False(TextFile.LooksBinary([]));
        Assert.False(TextFile.LooksBinary(late));
    }

    [Theory]
    [InlineData("hello", 10, "hello", "hello")]
    [InlineData("hello", 3, "hel", "llo")]
    [InlineData("héllo", 2, "h", "lo")]
    [InlineData("héllo", 3, "hé", "llo")]
    [InlineData("a🙂b", 4, "a", "b")]
    [InlineData("a🙂b", 5, "a🙂", "🙂b")]
    [InlineData("abc", 0, "", "")]
    public void A_prefix_and_a_suffix_never_split_a_character(string text, int maxBytes, string prefix, string suffix)
    {
        Assert.Equal(prefix, TextFile.Prefix(text, maxBytes));
        Assert.Equal(suffix, TextFile.Suffix(text, maxBytes));
        Assert.True(TextFile.ByteCount(TextFile.Prefix(text, maxBytes)) <= maxBytes);
        Assert.True(TextFile.ByteCount(TextFile.Suffix(text, maxBytes)) <= maxBytes);
    }

    [Fact]
    public void The_file_tools_speak_digests_as_64_hex_digits_or_absent()
    {
        Sha256Digest digest = Sha256Digest.Compute("content"u8);
        string hex = ExpectedDigest.Hex(digest);

        Assert.True(ExpectedDigest.TryParse(hex, out Sha256Digest? parsed));
        Assert.True(ExpectedDigest.TryParse("absent", out Sha256Digest? absent));

        Assert.Equal(64, hex.Length);
        Assert.Equal("sha256:" + hex, digest.ToString());
        Assert.Equal(digest, parsed);
        Assert.Null(absent);
        Assert.Equal((hex, "absent"), (ExpectedDigest.Format(digest), ExpectedDigest.Format(null)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Absent")]
    [InlineData("sha256:ed7002b439e9ac845f22357d822bac1444730fbdb6016d3ec9432297b9ec9f73")]
    [InlineData("ED7002B439E9AC845F22357D822BAC1444730FBDB6016D3EC9432297B9EC9F73")]
    [InlineData("ed7002b439e9ac845f22357d822bac1444730fbdb6016d3ec9432297b9ec9f7")]
    [InlineData("zd7002b439e9ac845f22357d822bac1444730fbdb6016d3ec9432297b9ec9f73")]
    public void Anything_else_is_not_an_expected_digest(string? text) => Assert.False(ExpectedDigest.TryParse(text, out _));

    [Fact]
    public void A_line_matcher_is_a_regular_expression_tried_against_one_line()
    {
        LineMatcher exact = LineMatcher.Create(@"^\s*return\b", ignoreCase: false);
        LineMatcher loose = LineMatcher.Create("NOTE|later", ignoreCase: true);

        Assert.True(exact.IsMatch("    return x;"));
        Assert.False(exact.IsMatch("    Return x;"));
        Assert.True(loose.IsMatch("// note: this"));
        Assert.True(loose.IsMatch("LATER now"));
        Assert.Equal(TimeSpan.FromSeconds(2), LineMatcher.MatchTimeout);
    }

    [Fact]
    public void A_pattern_that_is_not_a_regular_expression_is_refused_and_one_that_never_ends_is_stopped()
    {
        ToolException invalid = Assert.Throws<ToolException>(() => LineMatcher.Create("(unclosed", ignoreCase: false));
        LineMatcher catastrophic = LineMatcher.Create("^(a+)+$", ignoreCase: false, TimeSpan.FromMilliseconds(50));

        ToolException stopped = Assert.Throws<ToolException>(() => catastrophic.IsMatch(new string('a', 40) + "!"));

        Assert.Equal(ErrorCodes.ToolArgumentsInvalid, invalid.Code);
        Assert.Equal((ErrorCodes.RegexTimedOut, ErrorClass.Capacity), (stopped.Code, stopped.Class));
    }

    [Fact]
    public void A_shell_is_started_with_fixed_leading_arguments_then_its_bootstrap_and_the_command()
    {
        Assert.Equal(["-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command"], ShellInvocation.LeadingArguments("powershell"));
        Assert.Equal(["/d", "/s", "/c"], ShellInvocation.LeadingArguments("cmd"));
        Assert.Equal(["/d", "/s", "/c", "chcp 65001 >&0 & dir /b"], ShellInvocation.Arguments("cmd", "dir /b", "src"));
        Assert.Equal(7, ShellInvocation.Arguments("powershell", "Get-Date", cwd: null).Count);
        Assert.Equal(PowerShellBootstrap + "Get-Date", ShellInvocation.Arguments("powershell", "Get-Date", cwd: null)[^1]);
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid, Assert.Throws<ToolException>(() => ShellInvocation.LeadingArguments("bash")).Code);
        Assert.True(ShellInvocation.StartsInWorkspaceRoot("powershell"));
        Assert.False(ShellInvocation.StartsInWorkspaceRoot("cmd"));
    }

    [Fact]
    public void PowerShell_7_starts_as_Windows_PowerShell_does_without_the_redirection_encoding_it_has_already()
    {
        // Audit T7: 5.1 writes > and Out-File in UTF-16 unless told; 7 writes UTF-8 without a byte order mark by itself.
        Assert.Equal(ShellInvocation.LeadingArguments("powershell"), ShellInvocation.LeadingArguments("pwsh"));
        Assert.True(ShellInvocation.StartsInWorkspaceRoot("pwsh"));
        Assert.Equal(PowerShellBootstrap[WindowsModules.Length..].Replace("$PSDefaultParameterValues['Out-File:Encoding']='utf8';", string.Empty, StringComparison.Ordinal), ShellInvocation.Bootstrap("pwsh", cwd: null));
        Assert.EndsWith("$PSDefaultParameterValues['Out-File:Encoding']='utf8';", ShellInvocation.Bootstrap("powershell", "src"), StringComparison.Ordinal);
        Assert.Contains("PowerShell 7 (pwsh) is not installed", ShellInvocation.Unavailable("pwsh"), StringComparison.Ordinal);
        Assert.Equal("The shell 'bash' is not available in this session; use powershell or cmd.", ShellInvocation.Unavailable("bash"));
    }

    [Fact]
    public void The_bootstrap_gives_powershell_a_drive_rooted_at_the_workspace_and_a_directory_name_cannot_break_out_of_it()
    {
        Assert.Equal(PowerShellBootstrap, ShellInvocation.Bootstrap("powershell", cwd: null));
        Assert.Contains("Set-Location -LiteralPath 'ws:\\src\\app';", ShellInvocation.Bootstrap("powershell", "src/app"), StringComparison.Ordinal);
        Assert.Contains("Set-Location -LiteralPath 'ws:\\it''s; Remove-Item x #';", ShellInvocation.Bootstrap("powershell", "it's; Remove-Item x #"), StringComparison.Ordinal);
        Assert.Equal("chcp 65001 >&0 & ", ShellInvocation.Bootstrap("cmd", "any"));
        Assert.Equal("ws", ShellInvocation.WorkspaceDrive);
    }

    [Fact]
    public void The_command_line_quotes_the_command_the_way_each_interpreter_reads_it()
    {
        const string PowerShellPath = @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe";
        const string CmdPath = @"C:\Windows\System32\cmd.exe";
        string start = "\"" + PowerShellPath + "\" -NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"" + PowerShellBootstrap;

        Assert.Equal(
            start + "Write-Output \\\"a b\\\"; Get-Item 'C:\\x\\'\"",
            ShellInvocation.CommandLine(PowerShellPath, "powershell", "Write-Output \"a b\"; Get-Item 'C:\\x\\'", cwd: null));
        Assert.Equal(start + "Get-ChildItem C:\\x\\\\\"", ShellInvocation.CommandLine(PowerShellPath, "powershell", "Get-ChildItem C:\\x\\", cwd: null));
        Assert.Equal(start + "echo \\\\\\\"q\"", ShellInvocation.CommandLine(PowerShellPath, "powershell", "echo \\\"q", cwd: null));
        Assert.Equal(
            "\"" + CmdPath + "\" /d /s /c \"chcp 65001 >&0 & echo \"a b\" & dir \"C:\\x\\\"\"",
            ShellInvocation.CommandLine(CmdPath, "cmd", "echo \"a b\" & dir \"C:\\x\\\"", cwd: null));
    }
}
