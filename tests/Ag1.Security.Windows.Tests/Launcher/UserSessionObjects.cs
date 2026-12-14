namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// Runs on their own, after the parallel test classes, the tests that touch what the user's session shares (audit 2026-12-02,
/// C5 and W): they paint on the user's screen, press a key, change the access list of the user's window station or of the
/// user's folders above the temporary directory. Each restores what it changed in <c>finally</c>; running them alone keeps a
/// parallel test from meeting the change, and from removing a traverse entry another test needs.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class UserSessionObjects
{
    public const string Name = "User session objects";
}
