namespace Ag1.ToolHost.Tools;

/// <summary>Recognizes package downloads, network operations and parallel builds for the command planner.</summary>
internal static class CommandRequirements
{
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

    /// <summary>
    /// Whether a <c>dotnet build</c> command would use MSBuild's parallel worker nodes inside containment. Those
    /// workers use named pipes, which an AppContainer cannot create; fail before starting rather than waiting for
    /// a silent deadline. A caller can use <c>-m:1</c> to keep the build contained, or let Full access replay it.
    /// </summary>
    public static bool IsDotnetBuildThatNeedsHostControl(string command) =>
        Operations(command).Any(IsParallelDotnetBuildOperation);

    private static bool IsPackageNetworkOperation(string text)
    {
        // An explicit local-only request can try the read-only cache in the same
        // network-isolated sandbox. Do not offer Full Access solely for its verb.
        if (Starts(text, "npx --no-install") || Starts(text, "npx.cmd --no-install")
            || Starts(text, "npx --offline") || Starts(text, "npx.cmd --offline")
            || ((Starts(text, "npm") || Starts(text, "npm.cmd"))
                && text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).TakeWhile(static arg => arg is not "--")
                    .Contains("--offline", StringComparer.Ordinal)))
        {
            return false;
        }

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

    private static bool IsParallelDotnetBuildOperation(string text)
    {
        if (!TrySplitProgram(text, out string program, out string arguments)
            || !IsDotnetProgram(program)
            || !Starts(arguments, "build"))
        {
            return false;
        }

        return !HasSingleMsbuildNode(arguments);
    }

    private static bool TrySplitProgram(string text, out string program, out string arguments)
    {
        text = text.TrimStart();
        if (text.Length == 0)
        {
            program = string.Empty;
            arguments = string.Empty;
            return false;
        }

        if (text[0] is '\'' or '\"')
        {
            int end = text.IndexOf(text[0], 1);
            if (end <= 1)
            {
                program = string.Empty;
                arguments = string.Empty;
                return false;
            }

            program = text[1..end];
            arguments = text[(end + 1)..].TrimStart();
            return true;
        }

        int separator = text.IndexOfAny([' ', '\t']);
        program = separator < 0 ? text : text[..separator];
        arguments = separator < 0 ? string.Empty : text[separator..].TrimStart();
        return true;
    }

    private static bool IsDotnetProgram(string program)
    {
        string name = Path.GetFileName(program);
        return string.Equals(name, "dotnet", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "dotnet.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasSingleMsbuildNode(string arguments)
    {
        string[] words = arguments.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int index = 0; index < words.Length; index++)
        {
            string word = words[index];
            if (string.Equals(word, "-m:1", StringComparison.OrdinalIgnoreCase)
                || string.Equals(word, "/m:1", StringComparison.OrdinalIgnoreCase)
                || string.Equals(word, "--maxcpucount:1", StringComparison.OrdinalIgnoreCase)
                || string.Equals(word, "-maxcpucount:1", StringComparison.OrdinalIgnoreCase)
                || (index + 1 < words.Length
                    && (string.Equals(word, "-m", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(word, "/m", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(word, "--maxcpucount", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(word, "-maxcpucount", StringComparison.OrdinalIgnoreCase))
                    && string.Equals(words[index + 1], "1", StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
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
            while (end < command.Length && !char.IsWhiteSpace(command[end]) && command[end] is not '\'' and not '"' and not ';' and not '|' and not '&' and not ')' and not '}')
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
}
