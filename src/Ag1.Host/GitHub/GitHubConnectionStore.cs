using System.Text.Json;

namespace Ag1.Host.GitHub;

/// <summary>
/// What AG1 Sharp knows of its GitHub connection besides the tokens (2026-12-03), kept in <c>github.json</c> of the data directory: which
/// GitHub App the device sign-in uses (the build's own, <see cref="GitHubApp.ClientId"/>, unless the file names another, or an empty
/// <c>clientId</c> to turn it off), and how the connection was made, as whom, and what GitHub last said of it. The tokens themselves are
/// only ever in the vault.
/// </summary>
internal sealed class GitHubConnectionStore
{
    private readonly string _file;
    private readonly string? _fileClientId;
    private readonly bool _fileNamesClientId;
    private readonly string? _fileSlug;
    private readonly Lock _gate = new();
    private GitHubConnection? _connection;

    /// <summary>The store of the data directory <paramref name="dataDirectory"/>, read now; a file that cannot be read holds nothing.</summary>
    /// <param name="dataDirectory">The data directory.</param>
    /// <param name="builtIn">The client id of the build's own app; null for a build without one.</param>
    public GitHubConnectionStore(string dataDirectory, string? builtIn = GitHubApp.ClientId)
    {
        _file = Path.Combine(dataDirectory, "github.json");
        (_fileNamesClientId, _fileClientId, _fileSlug, _connection) = Read(_file);
        ClientId = _fileNamesClientId ? _fileClientId : builtIn is { Length: > 0 } ? builtIn : null;
        AppSlug = _fileNamesClientId ? _fileSlug : _fileSlug ?? (ClientId is null ? null : GitHubApp.Slug);
    }

    /// <summary>The client id of the GitHub App the device sign-in uses; null when there is none.</summary>
    public string? ClientId { get; }

    /// <summary>The app's name on github.com, for its pages; null when not known (another app named by the file without its slug).</summary>
    public string? AppSlug { get; }

    /// <summary>How the connection was made and what GitHub last said of it; null when not connected.</summary>
    public GitHubConnection? Connection
    {
        get
        {
            lock (_gate)
            {
                return _connection;
            }
        }
    }

    public bool TryUpdate(GitHubConnection? expected, GitHubConnection updated)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(expected, _connection))
            {
                return false;
            }

            Keep(updated);
            return true;
        }
    }

    /// <summary>Records the connection, or forgets it when null.</summary>
    public void Keep(GitHubConnection? connection)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            string partial = _file + ".partial";
            using (FileStream stream = File.Create(partial))
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartObject();
                if (_fileNamesClientId)
                {
                    writer.WriteString("clientId", _fileClientId ?? string.Empty);
                }

                if (_fileSlug is not null)
                {
                    writer.WriteString("appSlug", _fileSlug);
                }

                if (connection is not null)
                {
                    Write(writer, connection);
                }

                writer.WriteEndObject();
            }

            File.Move(partial, _file, overwrite: true);
            _connection = connection;
        }
    }

    private static void Write(Utf8JsonWriter writer, GitHubConnection connection)
    {
        writer.WriteStartObject("connection");
        writer.WriteString("way", connection.Way);
        writer.WriteString("login", connection.Login);
        writer.WriteString("name", connection.Name);
        writer.WriteStartArray("scopes");
        foreach (string scope in connection.Scopes)
        {
            writer.WriteStringValue(scope);
        }

        writer.WriteEndArray();
        writer.WriteString("tokenKind", connection.TokenKind);
        writer.WriteString("expiresAt", connection.ExpiresAt);
        writer.WriteString("connectedAt", connection.ConnectedAt);
        writer.WriteString("checkedAt", connection.CheckedAt);
        writer.WriteString("problem", connection.Problem);
        writer.WriteString("accessExpiresAt", connection.AccessExpiresAt);
        writer.WriteString("refreshExpiresAt", connection.RefreshExpiresAt);
        writer.WriteString("tokenDigest", connection.TokenDigest);
        writer.WriteString("refreshDigest", connection.RefreshDigest);
        writer.WriteString("cliWorkspace", connection.CliWorkspace);
        writer.WriteString("clientId", connection.ClientId);
        if (connection.UserId is { } userId)
        {
            writer.WriteNumber("userId", userId);
        }

        writer.WriteEndObject();
    }

    private static (bool Named, string? ClientId, string? Slug, GitHubConnection? Connection) Read(string file)
    {
        if (!File.Exists(file))
        {
            return (false, null, null, null);
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(file));
            JsonElement root = document.RootElement;
            bool named = root.TryGetProperty("clientId", out JsonElement given) && given.ValueKind == JsonValueKind.String;
            string? clientId = named && given.GetString() is { Length: > 0 and <= 64 } id && id.All(char.IsAsciiLetterOrDigit) ? id : null;
            string? slug = Text(root, "appSlug") is { Length: > 0 and <= 64 } name && name.All(static c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-') ? name : null;
            if (!root.TryGetProperty("connection", out JsonElement held) || held.ValueKind != JsonValueKind.Object || Text(held, "way") is not { } way)
            {
                return (named, clientId, slug, null);
            }

            string[] scopes = held.TryGetProperty("scopes", out JsonElement listed) && listed.ValueKind == JsonValueKind.Array
                ? [.. listed.EnumerateArray().Where(static scope => scope.ValueKind == JsonValueKind.String).Select(static scope => scope.GetString()!)]
                : [];
            var connection = new GitHubConnection(way, Text(held, "login"), Text(held, "name"), scopes, Text(held, "tokenKind"), Text(held, "expiresAt"), Text(held, "connectedAt"), Text(held, "checkedAt"), Text(held, "problem"))
            {
                AccessExpiresAt = Text(held, "accessExpiresAt"),
                RefreshExpiresAt = Text(held, "refreshExpiresAt"),
                TokenDigest = Text(held, "tokenDigest"),
                RefreshDigest = Text(held, "refreshDigest"),
                CliWorkspace = Text(held, "cliWorkspace"),
                ClientId = Text(held, "clientId"),
                UserId = held.TryGetProperty("userId", out JsonElement user) && user.ValueKind == JsonValueKind.Number && user.TryGetInt64(out long number) && number > 0 ? number : null,
            };
            return (named, clientId, slug, connection);
        }
        catch (Exception unreadable) when (unreadable is JsonException or IOException or UnauthorizedAccessException)
        {
            return (false, null, null, null);
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
