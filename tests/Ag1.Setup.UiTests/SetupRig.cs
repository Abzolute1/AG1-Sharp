namespace Ag1.Setup.UiTests;

/// <summary>Runs the setup window's tests one at a time: each drives a whole program on the one interactive desktop.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SetupRig
{
    public const string Name = "Setup";
}
