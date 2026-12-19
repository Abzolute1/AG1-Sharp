using Ag1.ToolHost.Tools;

namespace Ag1.ToolHost.Tests.Tools;

/// <summary>
/// Audit 2026-12-02, T1 and T2: a command that failed because of the sandbox says so in plain words, from the messages the
/// toolchains print in a container (measured); a command that succeeded, or failed for its own reasons, gets no note.
/// </summary>
public sealed class SandboxHintsTests
{
    public static TheoryData<string, string> Failures => new()
    {
        { "error NU1301: Unable to load the service index for source https://api.nuget.org/v3/index.json.", "no network" },
        { "error NU1101: Unable to find package Humanizer. No packages exist with this id in source(s): nuget.org", "no network" },
        { "npm ERR! code ENOTFOUND\nnpm ERR! errno ENOTFOUND", "no network" },
        { "WARNING: Retrying ... Failed to establish a new connection: [Errno 11001] getaddrinfo failed", "no network" },
        { "error: failed to download `serde v1.0.0`\nattempting to make an HTTP request, but --offline was specified", "no network" },
        { "fatal: transport 'https' not allowed", "git cannot reach a remote" },
        { "error: cannot lock ref 'HEAD': unable to create directory for C:/x/.git/HEAD", "Ask the user to run git init" },
        { "fatal: failed to stat 'C:/Users/someone': Permission denied", "Ask the user to run git init" },
        { "'node' is not recognized as an internal or external command,\noperable program or batch file.", "'node' is not a program in this sandbox" },
        { "Build FAILED.\n    0 Warning(s)\n    0 Error(s)\n\nTime Elapsed 00:05:00.31", "-m:1" },
        { "System.UnauthorizedAccessException: Access to the path is denied.\n   at System.IO.Pipes.NamedPipeServerStream.Create\n   at Microsoft.DotNet.Cli.Commands.Test.IPC.NamedPipeServer..ctor", "dotnet test cannot run in this sandbox" },
        { "Error: EPERM: operation not permitted, lstat 'C:\\'\n    at Object.realpathSync (node:fs:2744:25)", "a folder above the workspace" },
        { "  File \"C:\\py\\Lib\\multiprocessing\\connection.py\", line 532, in Pipe\nPermissionError: [WinError 5] Access is denied", "multiprocessing talks to its workers over a named pipe" },
        { "Error: [ag1s-sandbox-pipe] This Node (libuv 1.51.0) cannot give a child process a pipe", "which serves spawn, exec, execFile, their synchronous forms and node --test" },
    };

    /// <summary>
    /// 2026-12-11: the item cmdlets' refusal of a relative path blocks nothing, whatever the exit code, since the full path works in the
    /// sandbox: before, a command it failed was run again with the user's full rights to delete a scratch file.
    /// </summary>
    [Fact]
    public void An_item_cmdlets_bare_refusal_is_told_and_blocks_nothing_whatever_the_exit_code()
    {
        Assert.Equal((SandboxHints.ItemNote, (string?)null), SandboxHints.Find(1, "Remove-Item : Access is denied\nAt line:1 char:240"));
        Assert.Equal((SandboxHints.ItemNote, (string?)null), SandboxHints.Find(1, "Move-Item: Access is denied"));
        Assert.Equal((SandboxHints.ItemNote, (string?)null), SandboxHints.Find(null, "Remove-Item : Access is denied"));
        Assert.Equal((SandboxHints.ItemHiddenLead + SandboxHints.ItemNote, (string?)null), SandboxHints.Find(0, "Rename-Item : Access is denied\nafter"));

        // What else the output shows still blocks as it would alone, and the item note follows it.
        Assert.Equal(
            (SandboxHints.NodeNote + " " + SandboxHints.ItemNote, SandboxHints.Pipe),
            SandboxHints.Find(1, "Error: [ag1s-sandbox-pipe] This Node cannot\nRemove-Item : Access is denied"));

        // A refusal of the file's own rights names its path, and is no matter of the sandbox.
        Assert.Equal((null, null), SandboxHints.Find(1, "Remove-Item : Cannot remove item C:\\w\\a.txt: Access to the path 'C:\\w\\a.txt' is denied."));
    }

    /// <summary>
    /// A contained PowerShell cannot list a folder outside its session workspace. This is not the relative <c>ws:</c> spelling
    /// problem of Remove-Item: the command failed before the folder was read, so Full access may repeat that exact listing with
    /// the owner's Windows token. A later successful statement still prevents a replay of a compound command.
    /// </summary>
    [Fact]
    public void A_bare_GetChildItem_folder_refusal_is_a_folder_block_only_when_the_command_failed()
    {
        const string refused = "Get-ChildItem : Access is denied\nAt line:1 char:1";
        Assert.Equal((SandboxHints.FolderListNote, SandboxHints.Folders), SandboxHints.Find(1, refused));
        Assert.Equal((null, null), SandboxHints.Find(0, refused));

        // An output from a real NTFS ACL denial names its path; it must not be mistaken for the containment boundary.
        Assert.Equal((null, null), SandboxHints.Find(1, "Get-ChildItem : Access to the path 'C:\\w\\locked' is denied."));
    }

    /// <summary>
    /// 2026-12-11, trial of candidate 5bb57a4: the note asked for "the full path", and the model gave Join-Path $PWD 'name', which is ws:\name
    /// and refused the same way, twice, each with exit code 0. The note now says that nothing changed, that every ws: path is refused, $PWD
    /// among them, and which path works. (The test this replaces held the old wording, which named only a relative path.)
    /// </summary>
    [Fact]
    public void The_item_note_says_nothing_changed_that_every_ws_path_and_PWD_are_refused_and_names_the_real_path()
    {
        Assert.StartsWith("Nothing was deleted, renamed or moved:", SandboxHints.ItemNote, StringComparison.Ordinal);
        Assert.Contains("$PWD is ws:\\, so Join-Path $PWD 'name' is refused too.", SandboxHints.ItemNote, StringComparison.Ordinal);
        Assert.Contains("Remove-Item (Join-Path $PWD.ProviderPath 'name'), or (Get-Item name).FullName", SandboxHints.ItemNote, StringComparison.Ordinal);
    }

    [Fact]
    public void A_dotnet_method_given_a_ws_path_is_told_to_use_the_real_path_whatever_the_exit_code_and_blocks_nothing()
    {
        const string Tail = "Exception calling \"Delete\" with \"1\" argument(s): \"The given path's format is not supported.\"\n"
            + "At line:1 char:240\n+ ... ng']='utf8';[System.IO.File]::Delete((Join-Path $PWD 'debug-probe.mjs ...\nTrue";

        Assert.Equal((SandboxHints.DriveNote, (string?)null), SandboxHints.Find(0, Tail));
        Assert.Equal((SandboxHints.DriveNote, (string?)null), SandboxHints.Find(1, Tail));
        Assert.Equal((null, null), SandboxHints.Find(1, "Exception calling \"Delete\": \"The given path's format is not supported.\" C:\\a:b"));
    }

    [Theory]
    [InlineData("tail : The term 'tail' is not recognized as the name of a cmdlet, function, script file, or operable program. Check the spelling", "tail")]
    [InlineData("tail: The term 'tail' is not recognized as a name of a cmdlet, function, script file, or executable program.", "tail")]
    [InlineData("grep : The term 'grep' is not recognized as the name of a\ncmdlet, function, script file, or operable program.", "grep")]
    [InlineData("'head' is not recognized as an internal or external command,\r\noperable program or batch file.", "head")]
    [InlineData("C:\\t\\x.exe : The term 'C:\\t\\x.exe' is not recognized as the name of a cmdlet", "C:\\t\\x.exe")]
    public void A_missing_programs_name_is_read_from_powershells_and_cmds_message(string tail, string name)
    {
        Assert.Equal([name], SandboxHints.MissingPrograms(tail));
        Assert.Equal(SandboxHints.Program, SandboxHints.Find(1, tail).Blocked);
    }

    [Fact]
    public void Every_missing_name_is_read_once_in_order()
    {
        const string tail = "tail : The term 'tail' is not recognized as the name of a cmdlet\n'grep' is not recognized as an internal or external command\n"
            + "tail : The term 'tail' is not recognized as the name of a cmdlet";
        Assert.Equal(["tail", "grep"], SandboxHints.MissingPrograms(tail));
        Assert.Equal(
            "'tail' is a Unix command, and Windows has no program by that name: in PowerShell for tail -n N use Select-Object -Last N. "
            + "'grep' is a Unix command, and Windows has no program by that name: in PowerShell use Select-String -Pattern, or the grep tool.",
            SandboxHints.Find(1, tail).Note);
    }

    [Fact]
    public void A_command_that_prints_many_names_keeps_only_the_first_eight()
    {
        string tail = string.Concat(Enumerable.Range(0, 10_000).Select(static i => $"'p{i}' is not recognized as an internal or external command\n"));
        Assert.Equal(Enumerable.Range(0, SandboxHints.MaxMissing).Select(static i => $"p{i}"), SandboxHints.MissingPrograms(tail), StringComparer.Ordinal);
        Assert.Empty(SandboxHints.MissingPrograms("'" + new string('a', 261) + "' is not recognized as an internal or external command"));
    }

    [Theory]
    [InlineData("tail", "for tail -n N use Select-Object -Last N")]
    [InlineData("head", "for head -n N use Select-Object -First N")]
    [InlineData("grep", "use Select-String -Pattern, or the grep tool")]
    [InlineData("wc", "for wc -l use Measure-Object -Line")]
    [InlineData("which", "use Get-Command")]
    [InlineData("touch", "use New-Item -ItemType File")]
    [InlineData("sed", "use the -replace operator, or the edit tool")]
    [InlineData("awk", "use the -replace operator, or the edit tool")]
    public void A_unix_command_is_told_its_powershell_way_in_one_line(string name, string way) =>
        Assert.Equal(
            $"'{name}' is a Unix command, and Windows has no program by that name: in PowerShell {way}.",
            SandboxHints.Find(1, $"{name} : The term '{name}' is not recognized as the name of a cmdlet, function").Note);

    [Fact]
    public void Another_missing_program_is_told_it_is_not_in_the_sandbox_and_how_to_grant_it() =>
        Assert.Equal(
            ("'nmp' is not a program in this sandbox (no folder on its PATH has it). Check the name; if it is installed, the owner can grant its folder "
                + "(ag1s toolchain detect, then ag1s toolchain grant <dir>).", SandboxHints.Program),
            SandboxHints.Find(1, "nmp : The term 'nmp' is not recognized as the name of a cmdlet, function, script file, or operable program."));

    [Fact]
    public void A_missing_program_whose_name_cannot_be_read_is_told_and_blocks_nothing()
    {
        Assert.Empty(SandboxHints.MissingPrograms("The term is not recognized as the name of a cmdlet"));
        Assert.Equal((SandboxHints.UnreadNote, (string?)null), SandboxHints.Find(1, "The term is not recognized as the name of a cmdlet"));
        Assert.Equal((SandboxHints.UnreadNote, (string?)null), SandboxHints.Find(1, "'' is not recognized as an internal or external command"));
    }

    [Fact]
    public void A_javascript_realpath_is_told_of_the_native_one() =>
        Assert.Equal(
            (SandboxHints.FoldersNote + SandboxHints.RealpathNote, SandboxHints.Folders),
            SandboxHints.Find(1, "Error: EPERM: operation not permitted, lstat 'C:\\'\n    at Object.realpathSync (node:fs:2744:25)"));

    [Fact]
    public void A_node_refused_a_piped_child_is_blocked_on_the_pipe()
    {
        Assert.Equal((SandboxHints.NodeNote + SandboxHints.NodeLostNote, SandboxHints.Pipe), SandboxHints.Find(1, "Error: [ag1s-sandbox-pipe] ... it ended with 0xC0000005 (an access violation)"));
        Assert.Equal((SandboxHints.NodeNote, SandboxHints.Pipe), SandboxHints.Find(1, "  error: \"[ag1s-sandbox-pipe] This Node (libuv 1.51.0) cannot\"\n# fail 1"));
    }

    [Fact]
    public void A_refusal_known_only_from_the_preloads_file_is_told_and_blocks_only_a_command_that_failed()
    {
        Assert.Equal((SandboxHints.NodeNote, SandboxHints.Pipe), SandboxHints.Find(1, string.Empty, NodeRefusal.Refused));
        Assert.Equal((SandboxHints.NodeNote + SandboxHints.NodeLostNote, SandboxHints.Pipe), SandboxHints.Find(null, "exit=1", NodeRefusal.Lost));
        Assert.Equal((SandboxHints.NodeHiddenNote, (string?)null), SandboxHints.Find(0, "Node.js v22.17.0\nexit=1", NodeRefusal.Refused));
        Assert.Equal((SandboxHints.NodeHiddenNote + SandboxHints.NodeLostNote, (string?)null), SandboxHints.Find(0, string.Empty, NodeRefusal.Lost));

        // Output that only shows the marker, with nothing in the file, is told nothing when the command succeeded.
        Assert.Equal((null, null), SandboxHints.Find(0, "const MARKER = 'ag1s-sandbox-pipe';", NodeRefusal.None));
    }

    [Theory]
    [MemberData(nameof(Failures))]
    public void A_failure_the_sandbox_caused_is_named(string tail, string expected)
    {
        Assert.Contains(expected, SandboxHints.For(1, tail), StringComparison.Ordinal);
        Assert.Contains(expected, SandboxHints.For(null, tail), StringComparison.Ordinal);
    }

    [Fact]
    public void A_success_or_a_failure_of_the_commands_own_gets_no_note()
    {
        Assert.Null(SandboxHints.For(0, "error NU1301: Unable to load the service index"));
        Assert.Null(SandboxHints.For(1, "Calculator.cs(5,1): error CS1002: ; expected\nBuild FAILED.\n    0 Warning(s)\n    1 Error(s)"));
        Assert.Null(SandboxHints.For(1, "  Failed Calc.Tests.AdderTests.Adds [3 ms]"));
    }

    [Theory]
    [InlineData("npm install --no-audit")]
    [InlineData("npm ci --offline; npm ping")]
    [InlineData("npm ci --prefer-offline")]
    [InlineData("npm ci -- --offline")]
    [InlineData("npm ci")]
    [InlineData("npm create vite@latest webapp -- --template react-ts")]
    [InlineData("npm init vite@latest webapp")]
    [InlineData("npx vite@latest webapp")]
    [InlineData("npm config get registry; npm ping 2>&1 | Select-Object -Last 2")]
    [InlineData("Write-Output ready && npm.cmd install chess.js")]
    [InlineData("pnpm add chess.js")]
    [InlineData("pnpm create vite")]
    [InlineData("yarn install")]
    [InlineData("yarn create vite")]
    [InlineData("dotnet restore")]
    [InlineData("python -m pip install pytest")]
    public void Package_network_operations_are_recognised_before_an_offline_sandbox_starts_them(string command) =>
        Assert.True(CommandRequirements.IsPackageNetworkCommand(command));

    [Theory]
    [InlineData("dotnet build App.sln")]
    [InlineData("dotnet.exe build App.sln")]
    [InlineData("& 'C:\\Program Files\\dotnet\\dotnet.exe' build App.sln")]
    [InlineData("cd app; dotnet build App.sln | Select-Object -Last 4")]
    public void Parallel_dotnet_builds_are_recognised_before_a_contained_shell_starts_them(string command) =>
        Assert.True(CommandRequirements.IsDotnetBuildThatNeedsHostControl(command));

    [Theory]
    [InlineData("dotnet build App.sln -m:1")]
    [InlineData("dotnet.exe build App.sln --maxcpucount 1")]
    [InlineData("& 'C:\\Program Files\\dotnet\\dotnet.exe' build App.sln /m:1")]
    [InlineData("dotnet test App.sln")]
    [InlineData("Write-Output 'dotnet build App.sln'")]
    public void Single_process_or_non_build_commands_are_not_preflighted_as_parallel_dotnet_builds(string command) =>
        Assert.False(CommandRequirements.IsDotnetBuildThatNeedsHostControl(command));

    [Theory]
    [InlineData("npm ci --offline")]
    [InlineData("npm.cmd install --no-audit --offline")]
    [InlineData("npx --no-install tsc")]
    [InlineData("npx.cmd --offline tsc")]
    [InlineData("npm run test")]
    [InlineData("Write-Output 'npm install'")]
    [InlineData("npm run build; git status")]
    [InlineData("npm publish")]
    [InlineData("node scripts/build.mjs")]
    [InlineData("git status")]
    public void Local_or_publishing_operations_are_not_classified_as_package_network_work(string command) =>
        Assert.False(CommandRequirements.IsPackageNetworkCommand(command));

    [Theory]
    [InlineData("curl.exe -fsSL https://cdn.example.org/piece.svg -o public/pieces/wP.svg")]
    [InlineData("Invoke-WebRequest -Uri https://images.example.org/piece.svg -OutFile public/pieces/wP.svg")]
    [InlineData("$base='https://upload.wikimedia.org/wikipedia/commons'; foreach($name in 'wP'){ curl.exe -sSL \"$base/$name.svg\" -o \"public/$name.svg\" }")]
    public void Explicit_public_web_fetches_are_recognised_before_a_contained_shell_starts_them(string command) =>
        Assert.True(CommandRequirements.IsNetworkCommand(command));

    [Theory]
    [InlineData("curl.exe --version")]
    [InlineData("curl.exe http://127.0.0.1:4173/health")]
    [InlineData("Invoke-WebRequest https://localhost:4173/asset.svg -OutFile local.svg")]
    [InlineData("Write-Output 'curl https://cdn.example.org/piece.svg'")]
    public void Local_or_non_fetch_commands_are_not_classified_as_public_network_work(string command) =>
        Assert.False(CommandRequirements.IsNetworkCommand(command));
}
