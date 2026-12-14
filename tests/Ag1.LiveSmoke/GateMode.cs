namespace Ag1.LiveSmoke;

/// <summary>What the command line asks the gate to do.</summary>
internal enum GateMode
{
    /// <summary>The paid run: <c>AG1S_LIVE=1</c> and <c>--budget</c> required.</summary>
    Run = 0,

    /// <summary><c>--plan</c>: print the plan and the cost ceiling; nothing is started or sent.</summary>
    Plan,

    /// <summary><c>--check-key</c>: ask the gate's Host whether the key is stored; no model request is possible.</summary>
    CheckKey,

    /// <summary><c>--toolchain-sid</c>: print the toolchain capability's SID, for the key script's access entry.</summary>
    ToolchainSid,
}
