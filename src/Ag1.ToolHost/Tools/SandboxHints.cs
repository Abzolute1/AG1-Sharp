namespace Ag1.ToolHost.Tools;

/// <summary>
/// What the sandbox did to a command that failed, told to the model in plain words when the command's own output shows it
/// (audit 2026-12-02, T1 and T2). Each hint matches messages the toolchains print, measured in containers; the output itself
/// is kept as it was. None is given for a command that succeeded, but for a PowerShell item cmdlet's refusal, which a later
/// statement hides from the exit code, and a Node call the preload refused. Each names, as well, what of the sandbox stopped it
/// (2026-12-03), which the Kernel reads to offer the same command with the user's full rights; a tool host that runs with those
/// rights gives neither. An item cmdlet's refusal names nothing (2026-12-11), and a missing program names the programs too, which
/// the Kernel has the Host look for outside the sandbox before it offers anything.
/// </summary>
internal static class SandboxHints
{
    /// <summary>A named pipe outside <c>LOCAL\</c> could not be created.</summary>
    public const string Pipe = "pipe";

    /// <summary>A folder above the workspace could not be read.</summary>
    public const string Folders = "folders";

    /// <summary>The network was needed.</summary>
    public const string Network = "network";

    /// <summary>A program was not found in the sandbox; <see cref="MissingPrograms"/> names it, and the receipt keeps the names.</summary>
    public const string Program = "program";

    /// <summary>What the model is told when this Node could not give a child a pipe in the sandbox (<see cref="NodeSandbox"/>).</summary>
    internal const string NodeNote =
        "This Node cannot give a child process a pipe in the sandbox (its libuv is older than 1.53, which fixed that; it would hang). Here a child's "
        + "input and output go through files instead, which serves spawn, exec, execFile, their synchronous forms and node --test; what still needs "
        + "a real pipe was stopped at once: fork or an 'ipc' stdio entry, a pipe beyond fd 2, a detached child with pipes, or input written to a "
        + "child after it started. Do without it, or ask the user to run the command.";

    /// <summary>
    /// What the model is told when the preload refused a Node call during a command that still ended with 0, its failure hidden by a
    /// filter, a redirection or a later statement (2026-12-10): told, but nothing is run again.
    /// </summary>
    internal const string NodeHiddenNote =
        "A Node call in this command was refused by the sandbox, though the command ended with 0 (a filter, a redirection or a later statement hid that failure). "
        + NodeNote;

    /// <summary>Added to <see cref="NodeNote"/> when a synchronous child ran but its exit code was lost (2026-12-10, measured).</summary>
    internal const string NodeLostNote =
        " Here a child did run, but cmd.exe crashed at its end because its command redirects a stream (1>&2, 2>&1, >nul or >file), "
        + "so its exit code is lost: leave the redirection out of the command Node runs, or ask the user to run it.";

    /// <summary>A program asked for a folder above the workspace (audit 2026-12-02, W).</summary>
    internal const string FoldersNote =
        "A program asked for the attributes of a folder above the workspace (the volume root or the profiles folder), which no sandbox can see "
        + "without an administrator's setup. Run a script by its path in the workspace (node <file> works here); a tool that resolves real paths "
        + "itself cannot run in the sandbox: ask the user to run it, or to enable the optional setup for the folders above the workspace.";

    /// <summary>Added to <see cref="FoldersNote"/> when Node's JavaScript realpath asked (2026-12-10, measured in shell and verifier containers).</summary>
    internal const string RealpathNote =
        " In Node, fs.realpathSync(p) asks for every folder from the volume root down and fails here; "
        + "fs.realpathSync.native(p) resolves the same path and works.";

    /// <summary>
    /// PowerShell's item cmdlets on a path of the workspace's drive <c>ws:</c> (2026-12-10, measured in a write-tier container: the same
    /// cmdlets with the real path, and .NET's file methods, change the same files). 2026-12-11, measured again: a <c>ws:\</c> path is refused
    /// as a relative one is, and <c>$PWD</c> is <c>ws:\</c>, so <c>Join-Path $PWD 'name'</c>, which a model takes for the full path the note
    /// asked for, is refused too; the shell cannot be put at the real path instead (Set-Location to it is refused, "Access is denied").
    /// </summary>
    internal const string ItemNote =
        "Nothing was deleted, renamed or moved: in this sandbox Remove-Item, Rename-Item and Move-Item refuse every path on the workspace's drive ws: "
        + "with a bare \"Access is denied\", a relative path and ws:\\... alike, and $PWD is ws:\\, so Join-Path $PWD 'name' is refused too. "
        + "Give them the real path: Remove-Item (Join-Path $PWD.ProviderPath 'name'), or (Get-Item name).FullName; [IO.File]::Delete, [IO.File]::Move "
        + "and [IO.Directory]::Delete work with the real path too, and cmd's del fails here even with it.";

    /// <summary>Put before <see cref="ItemNote"/> when a later statement ended the command with 0, which PowerShell does after a cmdlet's error.</summary>
    internal const string ItemHiddenLead = "The command ended with 0 only because a later statement succeeded. ";

    /// <summary>
    /// A .NET method given a path built from <c>$PWD</c> (2026-12-11, trial of candidate 5bb57a4): <c>$PWD</c> is <c>ws:\</c>, which no .NET
    /// method can read, so <c>[IO.File]::Delete((Join-Path $PWD 'name'))</c> fails with "The given path's format is not supported".
    /// </summary>
    internal const string DriveNote =
        "$PWD here is ws:\\, the PowerShell drive of the workspace, and .NET methods such as [IO.File]::Delete cannot read a ws: path: "
        + "give them the real path, Join-Path $PWD.ProviderPath 'name' or (Get-Item name).FullName.";

    /// <summary>
    /// What the model is told when a program was not found and its name could not be read from the message: nothing is run again,
    /// since nothing says the run with full rights would find it.
    /// </summary>
    internal const string UnreadNote =
        "A program this command runs was not found in the sandbox (no folder on its PATH has it). Check the name; if it is installed, "
        + "the owner can grant its folder (ag1s toolchain detect, then ag1s toolchain grant <dir>).";

    private static readonly string[] ItemCmdlets = ["Remove-Item", "Rename-Item", "Move-Item"];

    /// <summary>
    /// Unix commands a model reaches for out of habit, with the PowerShell way (2026-12-11: tail, head and grep were each run again with
    /// the user's full rights in a 171-minute run, and failed there the same way). Kept small on purpose.
    /// </summary>
    private static readonly Dictionary<string, string> UnixWays = new(StringComparer.OrdinalIgnoreCase)
    {
        ["tail"] = "for tail -n N use Select-Object -Last N",
        ["head"] = "for head -n N use Select-Object -First N",
        ["grep"] = "use Select-String -Pattern, or the grep tool",
        ["wc"] = "for wc -l use Measure-Object -Line",
        ["which"] = "use Get-Command",
        ["touch"] = "use New-Item -ItemType File",
        ["sed"] = "use the -replace operator, or the edit tool",
        ["awk"] = "use the -replace operator, or the edit tool",
    };

    // PowerShell 5.1 says "as the name of a cmdlet", PowerShell 7 "as a name of a cmdlet"; a message may be wrapped at any space.
    private static readonly System.Text.RegularExpressions.Regex PowerShellMissing = new(
        @"The\s+term\s+'(?<name>[^'\r\n]+)'\s+is\s+not\s+recognized\s+as\s+(?:the|a)\s+name\s+of\s+a\s+cmdlet",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.NonBacktracking);

    private static readonly System.Text.RegularExpressions.Regex CmdMissing = new(
        @"'(?<name>[^'\r\n]+)'\s+is\s+not\s+recognized\s+as\s+an\s+internal\s+or\s+external\s+command",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.NonBacktracking);

    /// <summary>The most names a receipt keeps (review of 2026-12-11): the output is the command's, so it may print any number.</summary>
    public const int MaxMissing = 8;

    private const int MaxNameLength = 260;

    /// <summary>
    /// The names PowerShell or cmd said they could not find, in the order they were first said, each once, at most <see cref="MaxMissing"/>.
    /// The Kernel offers a command blocked for <see cref="Program"/> again only when the run with full rights would find every one of them (2026-12-11).
    /// </summary>
    public static IReadOnlyList<string> MissingPrograms(string tail)
    {
        var names = new List<string>();
        foreach (System.Text.RegularExpressions.Regex pattern in (System.Text.RegularExpressions.Regex[])[PowerShellMissing, CmdMissing])
        {
            foreach (System.Text.RegularExpressions.Match match in pattern.Matches(tail))
            {
                string name = match.Groups["name"].Value.Trim();
                if (name.Length is > 0 and <= MaxNameLength && !names.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    names.Add(name);
                }

                if (names.Count == MaxMissing)
                {
                    return names;
                }
            }
        }

        return names;
    }

    /// <summary>What the model is told of the programs <paramref name="names"/> that the sandbox did not find: one short line for each.</summary>
    internal static string MissingNote(IReadOnlyList<string> names)
    {
        IEnumerable<string> lines = names.Select(static name =>
            UnixWays.TryGetValue(Path.GetFileNameWithoutExtension(name), out string? way)
                ? $"'{name}' is a Unix command, and Windows has no program by that name: in PowerShell {way}."
                : $"'{name}' is not a program in this sandbox (no folder on its PATH has it).");
        bool other = names.Any(static name => !UnixWays.ContainsKey(Path.GetFileNameWithoutExtension(name)));
        return string.Join(' ', lines)
            + (other ? " Check the name; if it is installed, the owner can grant its folder (ag1s toolchain detect, then ag1s toolchain grant <dir>)." : string.Empty);
    }

    /// <summary>The hint for a command that ended with <paramref name="exitCode"/> (null when it was stopped) and printed <paramref name="tail"/>.</summary>
    public static string? For(int? exitCode, string tail) => Find(exitCode, tail).Note;

    /// <summary>
    /// The hint and what of the sandbox stopped the command; both null when neither the output nor <paramref name="refusal"/>, what
    /// the Node preload recorded in the command's own file (<see cref="NodeRefusals"/>), shows anything of the sandbox.
    /// </summary>
    public static (string? Note, string? Blocked) Find(int? exitCode, string tail, NodeRefusal refusal = NodeRefusal.None)
    {
        // An item cmdlet's refusal is told, and names nothing blocked, whatever the exit code (2026-12-11): the full path works in the
        // sandbox, so running the whole command again with the user's full rights would only delete or move a file the model can.
        // Anything else the output shows is told first, and blocks as it would alone.
        bool itemRefused = ItemCmdlets.Any(cmdlet => tail.Contains(cmdlet + " : Access is denied", StringComparison.Ordinal)
            || tail.Contains(cmdlet + ": Access is denied", StringComparison.Ordinal));
        (string? note, string? blocked) = Rest(exitCode, tail, refusal);
        string? item = itemRefused ? (exitCode == 0 ? ItemHiddenLead : string.Empty) + ItemNote : null;

        // A .NET method given a ws: path is told whatever the exit code, and blocks nothing: the real path works in the sandbox (2026-12-11).
        string? drive = tail.Contains("path's format is not supported", StringComparison.Ordinal) && Any(tail, "$PWD", "ws:") ? DriveNote : null;
        string? told = string.Join(' ', ((string?[])[note, item, drive]).OfType<string>());
        return (told.Length == 0 ? null : told, blocked);
    }

    private static (string? Note, string? Blocked) Rest(int? exitCode, string tail, NodeRefusal refusal)
    {
        // A Node call the preload refused is told even when a filter, a redirection or a later statement made the command end with 0;
        // then it names nothing blocked, since a command that succeeded is never run again (2026-12-10). The preload's refusal is
        // known then only from its file: output that merely shows the marker (its source read, say) is no refusal.
        if (exitCode == 0)
        {
            return refusal != NodeRefusal.None ? (NodeHiddenNote + (refusal == NodeRefusal.Lost ? NodeLostNote : string.Empty), null) : (null, null);
        }

        bool marked = tail.Contains(NodeSandbox.Marker, StringComparison.Ordinal);
        if (refusal != NodeRefusal.None || marked)
        {
            bool lost = refusal == NodeRefusal.Lost || (marked && tail.Contains("0xC0000005", StringComparison.Ordinal));
            return (NodeNote + (lost ? NodeLostNote : string.Empty), Pipe);
        }

        if (Any(tail, "Microsoft.DotNet.Cli.Commands.Test", "dotnet-test-pipe") && Any(tail, "NamedPipeServerStream", "Access to the path is denied"))
        {
            return ("dotnet test cannot run in this sandbox: it talks to each test application over a named pipe, and a sandbox cannot create one. "
                + "Build with dotnet build -m:1, then run each test project with dotnet run --project <dir> --no-build.", Pipe);
        }

        if (Any(tail, "EPERM: operation not permitted, lstat '", "EPERM: operation not permitted, realpath '", "EPERM: operation not permitted, stat '"))
        {
            return (FoldersNote + (tail.Contains("realpathSync", StringComparison.Ordinal) ? RealpathNote : string.Empty), Folders);
        }

        if (tail.Contains("multiprocessing", StringComparison.Ordinal) && Any(tail, "[WinError 5] Access is denied", "PermissionError: [WinError 5]"))
        {
            return ("Python's multiprocessing talks to its workers over a named pipe, and a sandbox cannot create one. Run in one process instead "
                + "(for example pytest without -n, or a loop in place of a Pool), or ask the user to run it.", Pipe);
        }

        if (Any(tail, "MSB4166", "NodeEndpointOutOfProcBase") || (tail.Contains("Build FAILED.", StringComparison.Ordinal) && tail.Contains(" 0 Error(s)", StringComparison.Ordinal)))
        {
            return ("MSBuild could not start an out-of-process build node: a sandbox cannot create the named pipe a node listens on. "
                + "Build in one process instead: add -m:1 (for example dotnet build -m:1).", Pipe);
        }

        if (tail.Contains("cannot lock ref 'HEAD': unable to create directory for", StringComparison.Ordinal)
            || (tail.Contains("failed to stat '", StringComparison.Ordinal) && tail.Contains("Permission denied", StringComparison.Ordinal)))
        {
            return ("git could not create a repository here: git init looks at every directory above the workspace, which a sandbox cannot see. "
                + "Ask the user to run git init in the workspace; status, diff, add, commit and log then work in the sandbox.", Folders);
        }

        if (Any(tail, "transport 'https' not allowed", "transport 'ssh' not allowed", "transport 'git' not allowed", "transport 'http' not allowed"))
        {
            return ("git cannot reach a remote from this sandbox: it has no network. Ask the user to fetch, pull or push.", Network);
        }

        if (Any(tail, "NU1301", "NU1101", "NU1102", "Unable to load the service index", "ENOTFOUND", "EAI_AGAIN", "Failed to establish a new connection",
            "No matching distribution found", "Could not resolve host", "failed to download", "attempting to make an HTTP request, but --offline", "module lookup disabled by GOPROXY=off"))
        {
            return ("This session has no network, and the package caches granted to it are read-only: a restore or install can only use packages "
                + "already in a cache the owner granted (ag1s toolchain detect, then ag1s toolchain grant <dir>). Ask the user to restore or install "
                + "the missing packages outside the sandbox, or to grant the cache that holds them.", Network);
        }

        // A program not found: blocked only with the names the message gives, which the Kernel looks for where the run with full rights
        // would look before it offers one (2026-12-11).
        if (MissingPrograms(tail) is { Count: > 0 } missing)
        {
            return (MissingNote(missing), Program);
        }

        return Any(tail, "is not recognized as an internal or external command", "is not recognized as the name of a cmdlet", "is not recognized as a name of a cmdlet")
            ? (UnreadNote, null)
            : (null, null);
    }

    /// <summary>
    /// Whether any unquoted shell operation is a package-manager action that normally
    /// needs egress. This deliberately excludes local package scripts and publishing:
    /// it exists only to avoid starting a known-offline restore/install inside a contained
    /// process and then making the model poll a silent job. A compound command must be
    /// examined operation by operation: <c>npm config get registry; npm ping</c> still
    /// needs a network receipt even though its first operation does not.
    /// </summary>
    public static bool IsPackageNetworkCommand(string command)
    {
        return Operations(command).Any(IsPackageNetworkOperation);
    }

    /// <summary>
    /// Whether a command is known to need egress before a contained shell starts it. Package
    /// bootstraps and explicit public HTTP(S) fetches take this route. The latter avoids a
    /// PowerShell wrapper reporting exit code zero after its child <c>curl</c> failed DNS,
    /// which otherwise hides the sandbox block and leaves a model guessing whether to retry.
    /// Loopback URLs and local commands remain contained.
    /// </summary>
    public static bool IsNetworkCommand(string command) =>
        IsPackageNetworkCommand(command) || (ContainsPublicHttpAddress(command) && ContainsWebFetcher(command));

    private static bool IsPackageNetworkOperation(string text)
    {
        return Starts(text, "npm install") || Starts(text, "npm ci") || Starts(text, "npm view") || Starts(text, "npm ping")
            || Starts(text, "npm create") || Starts(text, "npm init") || Starts(text, "npm exec")
            || Starts(text, "npm.cmd install") || Starts(text, "npm.cmd ci") || Starts(text, "npm.cmd view") || Starts(text, "npm.cmd ping")
            || Starts(text, "npm.cmd create") || Starts(text, "npm.cmd init") || Starts(text, "npm.cmd exec")
            || Starts(text, "npx") || Starts(text, "npx.cmd")
            || Starts(text, "pnpm install") || Starts(text, "pnpm add") || Starts(text, "pnpm fetch") || Starts(text, "pnpm view") || Starts(text, "pnpm create") || Starts(text, "pnpm dlx")
            || Starts(text, "yarn install") || Starts(text, "yarn add") || Starts(text, "yarn info") || Starts(text, "yarn create") || Starts(text, "yarn dlx")
            || Starts(text, "dotnet restore")
            || Starts(text, "pip install") || Starts(text, "pip download")
            || Starts(text, "python -m pip install") || Starts(text, "python -m pip download")
            || Starts(text, "py -m pip install") || Starts(text, "py -m pip download");
    }

    private static bool ContainsWebFetcher(string command)
    {
        string[] fetchers = ["invoke-webrequest", "invoke-restmethod", "curl.exe", "wget.exe", "curl", "wget", "iwr", "irm"];
        char quote = '\0';
        for (int index = 0; index < command.Length; index++)
        {
            char character = command[index];
            if (quote != '\0')
            {
                if (character == quote)
                {
                    quote = '\0';
                }

                continue;
            }

            if (character is '\'' or '"')
            {
                quote = character;
                continue;
            }

            foreach (string fetcher in fetchers)
            {
                if (ProgramAt(command, index, fetcher))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool ProgramAt(string command, int index, string program) =>
        (index == 0 || !ProgramCharacter(command[index - 1]))
        && index + program.Length <= command.Length
        && command.AsSpan(index, program.Length).Equals(program, StringComparison.OrdinalIgnoreCase)
        && (index + program.Length == command.Length || !ProgramCharacter(command[index + program.Length]));

    private static bool ProgramCharacter(char character) => char.IsLetterOrDigit(character) || character is '.' or '-' or '_';

    private static bool ContainsPublicHttpAddress(string command)
    {
        int start = 0;
        while (start < command.Length)
        {
            int https = command.IndexOf("https://", start, StringComparison.OrdinalIgnoreCase);
            int http = command.IndexOf("http://", start, StringComparison.OrdinalIgnoreCase);
            int address = https < 0 ? http : http < 0 ? https : Math.Min(https, http);
            if (address < 0)
            {
                return false;
            }

            int end = address;
            while (end < command.Length && !char.IsWhiteSpace(command[end]) && command[end] is not '\'' and not '"' and not ';' and not '|' and not '&' and not ')' and not '}' )
            {
                end++;
            }

            if (Uri.TryCreate(command[address..end], UriKind.Absolute, out Uri? parsed)
                && (string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                && !parsed.IsLoopback)
            {
                return true;
            }

            start = Math.Max(end, address + 1);
        }

        return false;
    }

    private static IEnumerable<string> Operations(string command)
    {
        int start = 0;
        char quote = '\0';
        for (int index = 0; index < command.Length; index++)
        {
            char character = command[index];
            if (quote != '\0')
            {
                if (character == quote)
                {
                    quote = '\0';
                }

                continue;
            }

            if (character is '\'' or '"')
            {
                quote = character;
                continue;
            }

            if (character is ';' or '|' or '&' or '\r' or '\n')
            {
                string operation = command[start..index].Trim();
                if (!string.IsNullOrEmpty(operation))
                {
                    yield return operation;
                }

                start = index + 1;
            }
        }

        string last = command[start..].Trim();
        if (!string.IsNullOrEmpty(last))
        {
            yield return last;
        }
    }

    private static bool Starts(string text, string operation) =>
        text.StartsWith(operation, StringComparison.OrdinalIgnoreCase)
        && (text.Length == operation.Length || char.IsWhiteSpace(text[operation.Length]) || text[operation.Length] is '|' or ';' or '&');

    private static bool Any(string text, params string[] markers) => markers.Any(marker => text.Contains(marker, StringComparison.Ordinal));
}
