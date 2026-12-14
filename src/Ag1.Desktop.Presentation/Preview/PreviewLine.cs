namespace Ag1.Desktop.Presentation.Preview;

/// <summary>One line of the preview's console or of its requests, as the model reads it: its kind (<c>error</c>, <c>GET 200</c>), its words, and where.</summary>
/// <param name="Kind">The console level, or a request's method and outcome.</param>
/// <param name="Text">The message, or the request's address.</param>
/// <param name="Where">The file and line a console line came from; null when it said none.</param>
/// <param name="Frame">On a mockup board (plan revision 177): the mockup's file whose frame the line came from; null for the page or the board.</param>
public sealed record PreviewLine(string Kind, string Text, string? Where = null, string? Frame = null)
{
    /// <summary>The line as the model reads it; on a board, with the frame it came from: <c>[error in home.html] …</c>.</summary>
    public override string ToString()
    {
        string kind = Frame is null ? Kind : Kind + " in " + Frame;
        return Where is null ? $"[{kind}] {Text}" : $"[{kind}] {Text} ({Where})";
    }
}
