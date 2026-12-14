using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Memory;

/// <summary>
/// The <c>memory</c> tool's calls (P4.4 contract 4; plan revision 38, S3). A write reads its scope's document as the
/// journal holds it now, checks the entry against the contract's limits and every source against the journal and the
/// file, stores the new document and settles with <c>memory.written</c>, which the journal accepts only when the
/// document it was made from is still the current one.
/// </summary>
internal sealed class MemoryCalls
{
    private readonly ExecutionScope _scope;
    private readonly OperationRecord _operation;

    public MemoryCalls(ExecutionScope scope, OperationRecord operation)
    {
        _scope = scope;
        _operation = operation;
    }

    private SessionRecord Record => _scope.Record;

    /// <summary>What a model is told when it writes about the owner while the owner has turned memories about them off.</summary>
    public const string OwnerOff = "The owner has turned memories about them off in Settings, Memories; nothing was saved.";

    /// <summary>What a model is told when it writes about the folder while the owner has turned notes about folders off.</summary>
    public const string FolderOff = "The owner has turned notes about folders off in Settings, Memories; nothing was saved.";

    /// <summary>
    /// Why a write is refused before anyone is asked (owner memory of 2026-12-12): its scope is one the owner turned off. A list is never
    /// refused, so that the model can still say what is kept; null when the call may go on.
    /// </summary>
    public static ToolException? Off(KernelOptions options, JsonElement arguments)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (Text(arguments, "op") is null or "list")
        {
            return null;
        }

        return ScopeOf(Text(arguments, "scope")) == MemoryScope.User
            ? options.OwnerMemory ? null : new ToolException(ErrorCodes.ActionDenied, OwnerOff)
            : options.FolderMemory ? null : new ToolException(ErrorCodes.ActionDenied, FolderOff);
    }

    public async Task<KernelPlan> PlanAsync(JsonElement arguments, IReadOnlyDictionary<string, string?>? verified)
    {
        string op = Text(arguments, "op")!;
        if (string.Equals(op, "list", StringComparison.Ordinal))
        {
            return new KernelPlan([], await ListAsync(Text(arguments, "scope"), Text(arguments, "query")).ConfigureAwait(false));
        }

        MemoryScope scope = ScopeOf(Text(arguments, "scope"));
        (MemoryDocument current, MemoryHead? head) = await MemoryStore.LoadAsync(_scope.Ports, scope, Record.WorkspaceId, CancellationToken.None).ConfigureAwait(false);
        await RequireSourcesAsync(arguments, verified).ConfigureAwait(false);
        string now = MemoryDocument.Stamp(_scope.Ports.Time.GetUtcNow());
        var entries = current.Entries.ToList();
        MemoryEntry changed;
        IReadOnlyList<MemoryId> added = [], updated = [], archived = [];
        switch (op)
        {
            case "add":
                changed = new MemoryEntry(
                    MemoryId.New(_scope.Ports.Ids),
                    Text(arguments, "kind") ?? DefaultKind,
                    Text(arguments, "text")!,
                    string.Equals(Text(arguments, "priority"), "core", StringComparison.Ordinal),
                    Text(arguments, "component"),
                    Sources(arguments) ?? [],
                    Active: true,
                    now,
                    now,
                    MemoryDocument.ByModel);
                entries.Add(changed);
                added = [changed.Id];
                break;
            case "update":
                MemoryEntry before = ActiveEntry(current, arguments);
                changed = before with
                {
                    Kind = Text(arguments, "kind") ?? before.Kind,
                    Text = Text(arguments, "text") ?? before.Text,
                    Core = Text(arguments, "priority") is { } priority ? string.Equals(priority, "core", StringComparison.Ordinal) : before.Core,
                    Component = Text(arguments, "component") ?? before.Component,
                    Sources = Sources(arguments) ?? before.Sources,
                    UpdatedUtc = now,
                    By = Text(arguments, "text") is null ? before.By : MemoryDocument.ByModel,
                };
                entries[entries.IndexOf(before)] = changed;
                updated = [changed.Id];
                break;
            default:
                // archive takes an active entry out of view; restore brings an archived one back.
                bool restoring = string.Equals(op, "restore", StringComparison.Ordinal);
                MemoryEntry was = Entry(current, arguments, active: !restoring);
                changed = was with { Active = restoring, UpdatedUtc = now };
                entries[entries.IndexOf(was)] = changed;
                updated = restoring ? [changed.Id] : [];
                archived = restoring ? [] : [changed.Id];
                break;
        }

        // At most 40 active entries: the journal refuses a 41st (D4, ProjectionCapacity), and nothing of the write is recorded.
        var next = current with { Version = current.Version + 1, Entries = entries };
        int active = next.Active.Count();

        BlobReference stored = await ReceiptStore.StoreAsync(_scope.Ports.Blobs, next.Encode()).ConfigureAwait(false);
        var written = new MemoryWritten(
            scope,
            next.Version,
            stored.Digest,
            active,
            added,
            updated,
            archived,
            scope == MemoryScope.Workspace ? Record.WorkspaceId : null,
            head?.Digest,
            _operation.Id);
        return new KernelPlan([written], CognitionJson.Build(writer =>
        {
            writer.WriteString("scope", Word(scope));
            writer.WriteNumber("version", next.Version);
            writer.WritePropertyName("entry");
            changed.Write(writer);
        }));
    }

    private static string? Text(JsonElement arguments, string name) =>
        arguments.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static IReadOnlyList<string>? Sources(JsonElement arguments) =>
        arguments.TryGetProperty("sources", out JsonElement sources) ? [.. sources.EnumerateArray().Select(static source => source.GetString()!)] : null;

    private static MemoryScope ScopeOf(string? word) => string.Equals(word, "user", StringComparison.Ordinal) ? MemoryScope.User : MemoryScope.Workspace;

    private static string Word(MemoryScope scope) => scope == MemoryScope.User ? "user" : "workspace";

    /// <summary>The kind of an entry added without one: a fact about the workspace or the user.</summary>
    private const string DefaultKind = "fact";

    private static MemoryEntry ActiveEntry(MemoryDocument document, JsonElement arguments) => Entry(document, arguments, active: true);

    private static MemoryEntry Entry(MemoryDocument document, JsonElement arguments, bool active)
    {
        string? text = Text(arguments, "id");
        if (!MemoryId.TryParse(text, out MemoryId id))
        {
            throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "id is not a memory entry id (mem_...).");
        }

        return document.Entries.FirstOrDefault(entry => entry.Id == id && entry.Active == active)
            ?? throw new ToolException(ErrorCodes.ToolArgumentsInvalid, $"The {Word(document.Scope)} memory has no {(active ? "active" : "archived")} entry {id}; op list shows them all, archived ones too.");
    }

    /// <summary>Every source resolves in this session by the journal's rules, and every file is as it is cited (contract 3).</summary>
    private async Task RequireSourcesAsync(JsonElement arguments, IReadOnlyDictionary<string, string?>? verified)
    {
        foreach (string source in Sources(arguments) ?? [])
        {
            if (!await _scope.Ports.Reader.ResolvesAsync(source, Record.SessionId, CancellationToken.None).ConfigureAwait(false))
            {
                throw new ToolException(ErrorCodes.ReferenceUnresolved, $"The reference {source} does not resolve in this session. Cite a file as file:<path>@sha256:<hex>, or an artifact, receipt, verification or episode of this session.");
            }
        }

        KernelToolRun.RequireFiles(arguments, verified);
    }

    /// <summary>
    /// The entries of one scope or both: the active ones first, then the archived ones (which <c>restore</c> brings back), each with its
    /// state; with <paramref name="query"/>, only those whose text or component holds every one of its words, in any case.
    /// </summary>
    private async Task<JsonElement> ListAsync(string? scope, string? query)
    {
        string[] words = query is null ? [] : query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        bool Matches(MemoryEntry entry) => words.All(word => entry.Text.Contains(word, StringComparison.OrdinalIgnoreCase) || (entry.Component?.Contains(word, StringComparison.OrdinalIgnoreCase) ?? false));
        MemoryScope[] scopes = scope is null ? [MemoryScope.Workspace, MemoryScope.User] : [ScopeOf(scope)];
        var documents = new List<MemoryDocument>(scopes.Length);
        foreach (MemoryScope one in scopes)
        {
            documents.Add((await MemoryStore.LoadAsync(_scope.Ports, one, Record.WorkspaceId, CancellationToken.None).ConfigureAwait(false)).Document);
        }

        return CognitionJson.Build(writer =>
        {
            foreach (MemoryDocument document in documents)
            {
                writer.WriteStartObject(Word(document.Scope));
                writer.WriteNumber("version", document.Version);
                writer.WriteStartArray("entries");
                foreach (MemoryEntry entry in document.Active.Concat(document.Entries.Where(static entry => !entry.Active)).Where(Matches))
                {
                    entry.Write(writer);
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }
        });
    }
}
