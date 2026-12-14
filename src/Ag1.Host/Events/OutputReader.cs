using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Preview;
using Ag1.Domain.Primitives;
using Ag1.Host.Preview;
using Ag1.Journal;

namespace Ag1.Host.Events;

/// <summary>
/// <c>outputs.read</c> and <c>outputs.open</c> (row D-P8-118, plan revision 193): what a session produced, from the same records
/// <c>conversation.read</c> reads, every turn of them: the files its calls' receipts say they created or changed (one row a file, however
/// often it changed, at its latest change; a file the session deleted again is not one, and one it only read never is), the pictures its
/// answers showed that the Host kept, and the drawings its answers gave as <c>svg</c> code blocks. The folder is never scanned. Opening
/// takes only a listed file, inside the session's folder, through the preview's own server and pane.
/// </summary>
internal sealed class OutputReader(JournalReader reader, ConversationReader conversations, Func<PreviewRequests?> preview)
{
    /// <summary>What a file that went from the folder says.</summary>
    public const string Gone = "This file is no longer in the chat's folder.";

    /// <summary>What a path that is not one of the session's files says.</summary>
    public const string NotOne = "Only a file this chat made or changed, inside its folder, opens here.";

    private const int MostCached = 16;

    /// <summary>The extensions opened as themselves; any other file opens as text.</summary>
    private static readonly string[] AsThemselves = [".html", ".htm", ".svg", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".avif"];

    private readonly ConcurrentDictionary<SessionId, (StreamVersion Version, IReadOnlyList<Found> Outputs)> _kept = new();

    /// <summary>The session's outputs, newest first, with one drawing's SVG text when asked for.</summary>
    public async Task<OutputsBody> ReadAsync(OutputsReadBody read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        IReadOnlyList<Found> all = await AllAsync(read.SessionId, cancellationToken).ConfigureAwait(false);
        List<OutputBody> listed = [.. all.Take(OutputLimits.MaxOutputs).Select(found =>
            read.Drawing is { } wanted && found.Svg is { } svg && string.Equals(found.Body.Id, wanted, StringComparison.Ordinal) ? found.Body with { Svg = svg } : found.Body)];
        int more = all.Count - listed.Count;
        return new OutputsBody(listed, more > 0 ? more : null);
    }

    /// <summary>Opens one of the session's files in the preview pane: a page, SVG or picture as itself, any other file as text.</summary>
    public async Task<OutputOpenResultBody> OpenAsync(OutputOpenBody open, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(open);
        PreviewRequests previews = preview() ?? throw new Ag1Exception(ErrorCodes.MethodUnavailable, "This Host shows no previews.");
        string wanted = Normal(open.Path);
        IReadOnlyList<Found> all = await AllAsync(open.SessionId, cancellationToken).ConfigureAwait(false);
        if (!all.Any(found => found.Body.Path is { } path && string.Equals(path, wanted, StringComparison.OrdinalIgnoreCase)) || PreviewTargets.FileOf(wanted) is not { } file)
        {
            return new OutputOpenResultBody(false, NotOne);
        }

        string named = string.Join('/', file.Components);
        WorkspaceFileServer server = await previews.Servers.ForAsync(open.SessionId, cancellationToken).ConfigureAwait(false);
        if (!server.Has(named))
        {
            return new OutputOpenResultBody(false, Gone);
        }

        if (!previews.Broker.HasPane)
        {
            return new OutputOpenResultBody(false, "The preview pane is not ready, so the file was not opened.");
        }

        string location = AsThemselves.Contains(Path.GetExtension(named), StringComparer.OrdinalIgnoreCase)
            ? server.Origin + "/" + string.Join('/', file.Components.Select(Uri.EscapeDataString))
            : server.TextOf(named);
        var request = new PreviewRequestBody(RandomNumberGenerator.GetHexString(32, lowercase: true), open.SessionId, PreviewActions.Open, location, server.Origin, Name: named, TimeoutMs: (int)PreviewBroker.OpenTime.TotalMilliseconds, Key: server.Key);
        try
        {
            _ = await previews.Broker.RunAsync(open.SessionId, request, cancellationToken).ConfigureAwait(false);
            return new OutputOpenResultBody(true);
        }
        catch (ToolException refused)
        {
            return new OutputOpenResultBody(false, refused.Message);
        }
    }

    /// <summary>Every output of the session, newest first; read again only when its stream grew.</summary>
    private async Task<IReadOnlyList<Found>> AllAsync(SessionId session, CancellationToken cancellationToken)
    {
        StreamVersion version = await reader.GetStreamVersionAsync(StreamId.ForSession(session), cancellationToken).ConfigureAwait(false);
        if (_kept.TryGetValue(session, out var kept) && kept.Version == version)
        {
            return kept.Outputs;
        }

        IReadOnlyList<Found> outputs = Gather(await conversations.AllTurnsAsync(session, cancellationToken).ConfigureAwait(false));
        if (_kept.Count >= MostCached)
        {
            _kept.Clear();
        }

        _kept[session] = (version, outputs);
        return outputs;
    }

    /// <summary>The outputs of <paramref name="turns"/> (oldest first), newest first.</summary>
    internal static IReadOnlyList<Found> Gather(IReadOnlyList<ConversationTurnBody> turns)
    {
        ArgumentNullException.ThrowIfNull(turns);
        var files = new Dictionary<string, (long Order, Found Found)>(StringComparer.OrdinalIgnoreCase);
        var shown = new List<(long Order, Found Found, string? Target)>();
        long order = 0;
        int drawings = 0;
        foreach (ConversationTurnBody turn in turns)
        {
            foreach (ConversationChangeBody change in turn.Changes ?? [])
            {
                string path = Normal(change.Path);
                if (string.Equals(change.Kind, ChangeKinds.Deleted, StringComparison.Ordinal) || path.Length is 0 or > OutputLimits.MaxPath)
                {
                    _ = files.Remove(path);
                    continue;
                }

                int slash = path.LastIndexOf('/');
                files[path] = (order++, new Found(new OutputBody(OutputKinds.File, path, Cut(slash >= 0 ? path[(slash + 1)..] : path), path)));
            }

            foreach (ConversationAnswerBody answer in turn.Answers)
            {
                string where = turn.Seq.ToString(CultureInfo.InvariantCulture) + "." + answer.Request.ToString(CultureInfo.InvariantCulture);
                foreach ((Found found, string target) in Pictures(answer, where))
                {
                    shown.Add((order++, found, target));
                }

                foreach (string svg in AnswerDrawings.Of(answer.Text))
                {
                    drawings++;
                    string name = AnswerDrawings.Title(svg) is { } title ? Cut(title) : "Drawing " + drawings.ToString(CultureInfo.InvariantCulture);
                    shown.Add((order++, new Found(new OutputBody(OutputKinds.Drawing, where + ".d" + drawings.ToString(CultureInfo.InvariantCulture), name), svg), null));
                }
            }
        }

        // A picture of a file the session made is that file's row, which opens it as it is now.
        return [.. files.Values.Select(static file => (file.Order, file.Found))
            .Concat(shown.Where(picture => picture.Target is null || !files.ContainsKey(Normal(picture.Target))).Select(static picture => (picture.Order, picture.Found)))
            .OrderByDescending(static output => output.Order)
            .Select(static output => output.Found)];
    }

    /// <summary>The pictures the Host kept for <paramref name="answer"/>, each named by its caption, its file's name or its number.</summary>
    private static IEnumerable<(Found Found, string Target)> Pictures(ConversationAnswerBody answer, string where)
    {
        if (answer.Images is not { Count: > 0 } images)
        {
            yield break;
        }

        var captions = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((string caption, string target) in AnswerPictures.Find(answer.Text))
        {
            captions.TryAdd(AnswerPictures.Key(target), caption.Trim());
        }

        for (int index = 0; index < images.Count; index++)
        {
            ConversationImageBody image = images[index];
            if (image.Digest is not { } digest || image.Problem is not null)
            {
                continue;
            }

            string name = captions.GetValueOrDefault(image.Target) is { Length: > 0 } caption ? caption
                : image.Target.StartsWith(AnswerPictures.ModelImage, StringComparison.Ordinal) ? "Picture " + image.Target[AnswerPictures.ModelImage.Length..]
                : AnswerPictures.IsData(image.Target) ? "Picture"
                : Normal(image.Target) is var path && path.LastIndexOf('/') is var slash and >= 0 ? path[(slash + 1)..] : Normal(image.Target);
            yield return (new Found(new OutputBody(OutputKinds.Picture, where + ".p" + index.ToString(CultureInfo.InvariantCulture), Cut(name.Length > 0 ? name : "Picture"), Digest: digest, Width: image.Width, Height: image.Height, MediaType: image.MediaType)), image.Target);
        }
    }

    /// <summary>A path as compared and shown: <c>/</c> between its parts, no leading <c>./</c>.</summary>
    private static string Normal(string path)
    {
        string forward = path.Replace('\\', '/');
        while (forward.StartsWith("./", StringComparison.Ordinal))
        {
            forward = forward[2..];
        }

        return forward;
    }

    /// <summary>A name at most <see cref="OutputLimits.MaxName"/> characters, one control character never among them.</summary>
    private static string Cut(string name)
    {
        string plain = string.Concat(name.Select(static c => char.IsControl(c) ? ' ' : c)).Trim();
        return plain.Length <= OutputLimits.MaxName ? plain : plain[..(OutputLimits.MaxName - 1)] + "…";
    }

    /// <summary>One output, with a drawing's SVG text kept beside it for the one read that asks for it.</summary>
    internal sealed record Found(OutputBody Body, string? Svg = null);
}
