namespace Ag1.ToolHost.Tests.Tools;

/// <summary>Exercise real Git processes separately from unrelated job, process and memory limit tests.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class GitProcesses
{
    public const string Name = "Git processes";
}
