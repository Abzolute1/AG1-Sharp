namespace Ag1.ToolHost.Tools;

/// <summary>What the Node preload recorded during one command (<see cref="NodeRefusals"/>).</summary>
internal enum NodeRefusal
{
    /// <summary>Nothing was refused.</summary>
    None,

    /// <summary>A call that needed a real pipe was refused.</summary>
    Refused,

    /// <summary>cmd.exe given a file ended with 0xC0000005, so its child's exit code was lost.</summary>
    Lost,
}
