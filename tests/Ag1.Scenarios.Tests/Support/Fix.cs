using Ag1.Testing.Tools;

namespace Ag1.Scenarios.Tests.Support;

/// <summary>The fix of the fixture workspace's defect, as a model's <c>write</c> gives it.</summary>
internal static class Fix
{
    /// <summary>The source of <c>src/Calc.cs</c> as the fixture has it.</summary>
    public const string Broken = "namespace App;\n\npublic static class Calc\n{\n    public static int Add(int a, int b) => a - b;\n}\n";

    /// <summary>The arguments of the write that makes <c>Add</c> add.</summary>
    public static string Calc =>
        "{\"path\":\"src/Calc.cs\",\"content\":\"namespace App;\\n\\npublic static class Calc\\n{\\n    public static int Add(int a, int b) => a + b;\\n}\\n\",\"expectedSha256\":\""
        + ScriptedToolHost.Hex(ScriptedToolHost.DigestOf(Broken)) + "\"}";
}
