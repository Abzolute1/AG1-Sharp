namespace Tally.App;

/// <summary>Builds the greeting printed by <c>tally --hello</c>.</summary>
public static class Greeter
{
    public static string Greet(string name)
    {
        string trimmed = name.Trim();
        return trimmed.Length == 0 ? "Hello!" : "Hello, " + trimmed + "!";
    }
}
