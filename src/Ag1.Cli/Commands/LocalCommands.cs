using System.CommandLine;

namespace Ag1.Cli.Commands;

/// <summary><c>ag1s local</c> (local models of 2026-12-03): models, backends, downloads and this PC.</summary>
internal static class LocalCommands
{
    public static Command Create(CliContext context)
    {
        var local = new Command("local", "Local models: your model files, the llama.cpp builds that run them, and downloads of both.");
        local.Subcommands.Add(LocalModelCommands.Models(context));
        local.Subcommands.Add(LocalBackendCommands.Create(context));
        local.Subcommands.Add(LocalDownloadCommands.Create(context));
        local.Subcommands.Add(LocalModelCommands.Spec(context));
        return local;
    }
}
