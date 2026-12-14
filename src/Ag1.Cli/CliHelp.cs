namespace Ag1.Cli;

/// <summary>
/// What <c>ag1s --help</c> prints (audit 2026-12-02, P12): the commands grouped by what a person wants to do, each with an example.
/// A command's own <c>--help</c> lists all of its options.
/// </summary>
internal static class CliHelp
{
    /// <summary>The words that ask for this help at the top level.</summary>
    public static bool Asks(string[] args) => args is ["--help"] or ["-h"] or ["-?"] or ["/?"] or ["help"];

    /// <summary>The help of build <paramref name="buildId"/>.</summary>
    public static string Text(string buildId) =>
        $"""
        AG1 Sharp {buildId}: a coding agent that works in a sandbox, only in the folders you grant it.

        Start
          ag1s                                   Chat in the current folder. An empty line ends the chat.
          ag1s run --prompt "Fix the build"      One turn in the current folder, then exit.
          ag1s run --workspace D:\code\app       Chat in another folder.
          ag1s run --prompt "Add tests" --detach Start a turn and return; it keeps running.

        Follow your sessions
          ag1s session list                      Your sessions and what each is doing.
          ag1s session stop <session>            Stop a turn that is running.
          ag1s session send <session> --prompt   Send a message into a session and print its turn.
          ag1s session rename <session> "Title"  Also: pin, unpin, archive, restore, delete, resume, close.
          ag1s undo <operation>                  Undo one write or edit.

        Goals that run for longer
          ag1s run --goal "Make the tests pass" --criterion "dotnet test passes"
          ag1s goal review <session>             Answer a goal's review.
          ag1s goal continue <session>           Continue an executing goal after its turn was stopped.
          ag1s goal cancel <session>             Give a goal up.

        What the model is told about you
          ag1s memory list                       Every entry here is given to the model with each message.
          ag1s memory add "Answer briefly"       Add one; also: edit, archive, restore, forget <id>.
          ag1s memory off                        Give no model these entries; 'ag1s memory on' gives them again.

        Models and keys
          ag1s provider list                     Providers, and whether each is connected.
          ag1s provider add <provider>           Add a provider's key; it is checked before it is stored.
          ag1s model list                        The models you can use; * marks the one in use.
          ag1s model use <model>                 Choose the model of new sessions.
          ag1s local models                      Model files on this PC; * marks the one the local server starts with.
          ag1s local models use <id>             Start the local server with this model.
          ag1s usage                             What the model requests used and cost.

        Folders and access
          ag1s workspace grant <folder>          Let the agent work in a folder.
          ag1s workspace list                    The folders it may work in.
          ag1s policy show                       When the agent asks you before it acts.
          ag1s toolchain detect                  Compilers and package caches the sandbox may use.

        Tools and the Host
          ag1s mcp list                          The MCP servers the agent may use.
          ag1s mcp search <words>                The catalog of MCP servers you can add.
          ag1s github connect                    Connect GitHub in your browser; no token to paste.
          ag1s github access                     How far models may reach your repositories.
          ag1s github activity                   What models did on GitHub, newest first.
          ag1s host status                       Whether the Host, the background process that does the work, runs.
          ag1s host logs                         The end of the Host's log, when something went wrong.
          ag1s setup install                     Install this release for you.

        More: 'ag1s <command> --help' lists everything a command takes, for example 'ag1s run --help'.
        Exit codes: 0 done, 1 failed, 2 the command line was wrong, 3 this Windows is too old, 4 a person had to answer and nobody could.

        """;
}
