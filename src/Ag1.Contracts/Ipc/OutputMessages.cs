using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// What a session produced, for the session panel's Outputs (row D-P8-118, plan revision 193): the files its <c>write</c> and <c>edit</c>
/// calls created or changed, the pictures its answers showed and the drawings its answers gave as <c>svg</c> code blocks, read from the
/// journal's own records and never from the folder. A file the model only read is not one.
/// </summary>
public static class OutputMethods
{
    /// <summary>The session's outputs, newest first (<see cref="OutputsReadBody"/>, answered with <see cref="OutputsBody"/>).</summary>
    public const string Read = "outputs.read";

    /// <summary>
    /// Owner only: opens a file of the outputs in the preview pane (<see cref="OutputOpenBody"/>, answered with
    /// <see cref="OutputOpenResultBody"/>): a page, SVG or picture as itself, any other file read-only as text. Only a file inside the
    /// session's folder is opened; the Host decides, as it does for the preview.
    /// </summary>
    public const string Open = "outputs.open";

    /// <summary>The methods only an owner connection may send.</summary>
    public static IReadOnlyList<string> OwnerOnly { get; } = [Open];
}

/// <summary>The kinds of output.</summary>
public static class OutputKinds
{
    /// <summary>A file of the session's folder the model created or changed through its tools.</summary>
    public const string File = "file";

    /// <summary>A picture an answer showed, kept by the Host when the answer was final.</summary>
    public const string Picture = "picture";

    /// <summary>A drawing an answer gave as an <c>svg</c> code block.</summary>
    public const string Drawing = "drawing";
}

/// <summary>The bounds of <c>outputs.read</c>.</summary>
public static class OutputLimits
{
    /// <summary>The most outputs listed; the oldest past it are counted in <see cref="OutputsBody.More"/>.</summary>
    public const int MaxOutputs = 200;

    /// <summary>The longest name or path given, in characters; a longer one is cut with an ellipsis.</summary>
    public const int MaxName = 260;

    /// <summary>The longest path of a file listed; a file whose path is longer is left out.</summary>
    public const int MaxPath = 1_024;
}

/// <summary><c>outputs.read</c>'s request.</summary>
/// <param name="SessionId">The session.</param>
/// <param name="Drawing">The id of one drawing whose SVG text is wanted with it; absent for the list alone.</param>
public sealed record OutputsReadBody(SessionId SessionId, string? Drawing = null);

/// <summary>The answer to <c>outputs.read</c>.</summary>
/// <param name="Outputs">The outputs, newest first, at most <see cref="OutputLimits.MaxOutputs"/>.</param>
/// <param name="More">How many older ones were left out; absent when none.</param>
public sealed record OutputsBody(IReadOnlyList<OutputBody> Outputs, int? More = null);

/// <summary>One output.</summary>
/// <param name="Kind">One of <see cref="OutputKinds"/>.</param>
/// <param name="Id">What it is known by in this session: a file's path, a picture's or drawing's place in its answer.</param>
/// <param name="Name">What it is called: a file's name, a picture's caption or file name, a drawing's title or "Drawing" and its number.</param>
/// <param name="Path">A file's path in the session's folder, with <c>/</c> between its parts; absent for a picture or a drawing.</param>
/// <param name="Digest">A kept picture's blob, read with <c>image.read</c>; absent otherwise.</param>
/// <param name="Width">A kept picture's width in pixels; 0 otherwise.</param>
/// <param name="Height">A kept picture's height in pixels; 0 otherwise.</param>
/// <param name="MediaType">A kept picture's media type; absent otherwise.</param>
/// <param name="Svg">The drawing's SVG text, only when <see cref="OutputsReadBody.Drawing"/> named it; absent otherwise.</param>
public sealed record OutputBody(string Kind, string Id, string Name, string? Path = null, Sha256Digest? Digest = null, int Width = 0, int Height = 0, string? MediaType = null, string? Svg = null);

/// <summary><c>outputs.open</c>'s request.</summary>
/// <param name="SessionId">The session.</param>
/// <param name="Path">The file's path in the session's folder, as <see cref="OutputBody.Path"/> gives it.</param>
public sealed record OutputOpenBody(SessionId SessionId, string Path);

/// <summary>The answer to <c>outputs.open</c>.</summary>
/// <param name="Opened">Whether the pane shows it now.</param>
/// <param name="Problem">Why it was not opened, in one quiet sentence; absent when it was.</param>
public sealed record OutputOpenResultBody(bool Opened, string? Problem = null);
