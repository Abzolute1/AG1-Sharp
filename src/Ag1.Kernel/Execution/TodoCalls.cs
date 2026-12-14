using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Execution;

/// <summary>
/// The <c>todo</c> tool's calls as journal events (plan revision 36; D-P8-65, the owner's step list of 2026-12-04). A call adds or
/// updates one item, or several at once through <c>items</c>, and the Kernel is lenient where the list's rules allow it: an item added
/// with a status takes it in the same batch, an item set in progress moves the one that was back to open, and an update that changes
/// nothing succeeds and changes nothing. What the rules do not allow (an id the list does not have, a done or cancelled item changed,
/// more open items than the list holds) is refused before anything is written, with what to send instead. Update batches are first
/// simulated against a private copy, so a later invalid selector cannot leave an earlier update committed. The journal still checks
/// every event, so these words never widen what is accepted.
/// </summary>
internal sealed class TodoCalls
{
    /// <summary>The most items the list holds that are not done or cancelled: the journal's own limit.</summary>
    public const int MaxOpen = 50;

    private readonly CognitionRecord _state;
    private readonly IIdSource _ids;
    private readonly Dictionary<TodoItemId, TodoItem> _items;
    private readonly List<EventPayload> _events = [];
    private readonly List<TodoItemId> _touched = [];
    private TodoItemId? _busy;
    private int _created;

    public TodoCalls(CognitionRecord state, IIdSource ids)
    {
        (_state, _ids) = (state, ids);
        _items = state.Todos.ToDictionary(static item => item.Id);
        _busy = state.Todos.FirstOrDefault(static item => item.Status == TodoStatus.InProgress)?.Id;
    }

    /// <summary>The events and the result of a call with <paramref name="arguments"/>, which the tool's schema has checked.</summary>
    public KernelPlan Plan(JsonElement arguments)
    {
        string? op = Text(arguments, "op");
        if (op is not ("add" or "update"))
        {
            return new KernelPlan([], CognitionJson.Todos(_state));
        }

        bool adding = string.Equals(op, "add", StringComparison.Ordinal);
        List<Wanted> wanted = Wants(arguments, adding);
        int position = arguments.TryGetProperty("position", out JsonElement given) && given.ValueKind == JsonValueKind.Number ? given.GetInt32() : _state.NextPosition;
        int changes = wanted.Count(static one => !one.Adds);
        if (changes == 0)
        {
            Add(wanted, position);
        }
        else if (changes == wanted.Count)
        {
            ValidateUpdates(wanted);
            foreach (Wanted one in wanted)
            {
                Update(one);
            }
        }
        else
        {
            Mixed(wanted, position);
        }

        bool single = !arguments.TryGetProperty("items", out _) && wanted.Count == 1;
        List<TodoItem> touched = [.. _touched.Distinct().Select(id => _items[id])];

        // A batch with an item taken by its own shape rather than by op says what it did of each kind (2026-12-10).
        string? summary = wanted.Any(one => one.Adds != adding)
            ? string.Create(CultureInfo.InvariantCulture, $"{changes} changed, {wanted.Count - changes} added, in the order given")
            : null;
        return new KernelPlan(_events, CognitionJson.TodoReceipt(touched, _items.Values, single && touched.Count == 1, summary));
    }

    /// <summary>
    /// A batch of new items and changes (2026-12-10): every change is checked first, then each item is applied in the order given,
    /// a new one at the next place from <paramref name="position"/>. A batch refused anywhere writes nothing, as every call.
    /// </summary>
    private void Mixed(List<Wanted> wanted, int position)
    {
        ValidateUpdates(wanted.Where(static one => !one.Adds));
        List<Wanted> adds = [.. wanted.Where(static one => one.Adds)];

        // A new item counts as open from its add until its status lands, so one added closed needs a place for that moment.
        Capacity(adds.Count(static one => !Closed(one.Status)) + (adds.Any(static one => Closed(one.Status)) ? 1 : 0), closing: false);
        int at = position;
        foreach (Wanted one in wanted)
        {
            if (one.Adds)
            {
                AddOne(one, at++);
            }
            else
            {
                Update(one);
            }
        }
    }

    /// <summary>
    /// Adds the items in order from <paramref name="position"/>. Those added done or cancelled are written first, so that each takes
    /// a place on the list only for the moment before its status lands.
    /// </summary>
    private void Add(List<Wanted> wanted, int position)
    {
        int staying = wanted.Count(static one => !Closed(one.Status));
        Capacity(staying, closing: staying < wanted.Count);
        var placed = wanted.Select((one, index) => (One: one, Position: position + index)).ToList();
        foreach ((Wanted one, int at) in placed.Where(static entry => Closed(entry.One.Status)).Concat(placed.Where(static entry => !Closed(entry.One.Status))))
        {
            AddOne(one, at);
        }
    }

    /// <summary>Refuses a call that would leave more than <see cref="MaxOpen"/> items open with <paramref name="staying"/> more.</summary>
    private void Capacity(int staying, bool closing)
    {
        int open = _items.Values.Count(static item => item.Status is TodoStatus.Open or TodoStatus.InProgress);
        if (open + staying > MaxOpen || (closing && open >= MaxOpen))
        {
            int room = Math.Max(0, MaxOpen - open);
            throw new ToolException(
                ErrorCodes.ProjectionCapacity,
                string.Create(CultureInfo.InvariantCulture, $"The list has {open} items that are not done or cancelled and holds at most {MaxOpen}, so {room} more fit: ")
                + "mark finished items done or cancelled (op update) first, or add fewer.");
        }
    }

    /// <summary>Adds one item at <paramref name="at"/>; one added with a status takes it in the same batch.</summary>
    private void AddOne(Wanted one, int at)
    {
        var added = new TodoAdded(TodoItemId.New(_ids), one.Text!, at);
        _events.Add(added);
        _items[added.ItemId] = new TodoItem(added.ItemId, added.Text, TodoStatus.Open, at, _state.TodoCount + ++_created);
        _touched.Add(added.ItemId);
        if (one.Status is { } status and not TodoStatus.Open)
        {
            Set(added.ItemId, null, status, null);
        }
    }

    private void Update(Wanted one)
    {
        TodoItem item = Find(one);
        TodoItemId id = item.Id;
        string? text = one.Text is { } given && !string.Equals(given, item.Text, StringComparison.Ordinal) ? given : null;
        TodoStatus? status = one.Status is { } wanted && wanted != item.Status ? wanted : null;
        int? position = one.Position is { } moved && moved != item.Position ? moved : null;
        _touched.Add(id);
        if (text is null && status is null && position is null)
        {
            // Already as asked: nothing to write, and nothing to refuse.
            return;
        }

        if (Closed(item.Status))
        {
            throw new ToolException(
                ErrorCodes.PreconditionViolated,
                $"Item {TodoNumbers.Short(item)} is {CognitionJson.Word(item.Status)}, and a done or cancelled item stays so: add a new item (op add) for the work that remains.");
        }

        Set(id, text, status, position);
    }

    /// <summary>
    /// Checks the whole update batch against a detached copy of the list before the real pass changes anything in memory.
    /// It mirrors <see cref="Update"/>, including the hand-off of the item in progress. A refused batch never wrote anything
    /// even without this pass: the events of a call are appended together, and only when planning succeeds. What the pass adds
    /// is the refusal of a batch that names one item twice, and a failure whose listed choices show the list as it stands
    /// rather than as the batch's earlier entries would have left it.
    /// </summary>
    private void ValidateUpdates(IEnumerable<Wanted> wanted)
    {
        var planned = new Dictionary<TodoItemId, TodoItem>(_items);
        var selected = new HashSet<TodoItemId>();
        TodoItemId? busy = _busy;
        foreach (Wanted one in wanted)
        {
            TodoItem item = Find(one, planned);
            TodoItemId id = item.Id;
            if (!selected.Add(id))
            {
                throw new ToolException(
                    ErrorCodes.PreconditionViolated,
                    $"The update batch names item {TodoNumbers.Short(item)} more than once. Send each to-do at most once." + Choices());
            }

            string? text = one.Text is { } given && !string.Equals(given, item.Text, StringComparison.Ordinal) ? given : null;
            TodoStatus? status = one.Status is { } requested && requested != item.Status ? requested : null;
            int? position = one.Position is { } moved && moved != item.Position ? moved : null;
            if (text is null && status is null && position is null)
            {
                continue;
            }

            if (Closed(item.Status))
            {
                throw new ToolException(
                    ErrorCodes.PreconditionViolated,
                    $"Item {TodoNumbers.Short(item)} is {CognitionJson.Word(item.Status)}, and a done or cancelled item stays so: add a new item (op add) for the work that remains.");
            }

            if (status == TodoStatus.InProgress && busy is { } prior && prior != id)
            {
                planned[prior] = planned[prior] with { Status = TodoStatus.Open };
            }

            if (status == TodoStatus.InProgress)
            {
                busy = id;
            }
            else if (status is not null && busy == id)
            {
                busy = null;
            }

            planned[id] = item with { Text = text ?? item.Text, Status = status ?? item.Status, Position = position ?? item.Position };
        }
    }

    /// <summary>
    /// Resolves one update selector without ever inferring identity from a partial title. A model may use the exact
    /// visible title as a recovery path, or redundantly with an id; the pair is accepted only when both select the same
    /// live item. The failure includes copy-safe live choices.
    /// </summary>
    private TodoItem Find(Wanted one) => Find(one, _items);

    /// <summary>
    /// Finds against either the live list or a detached validation copy; errors always expose the live, unmodified recovery roster. An id
    /// is the short one the model is shown (<c>t7</c>, or <c>#7</c> or <c>7</c>), or the journal's <c>tdo_...</c>, which earlier turns
    /// and older sessions showed.
    /// </summary>
    private TodoItem Find(Wanted one, IReadOnlyDictionary<TodoItemId, TodoItem> items)
    {
        if (one.Id is { } given)
        {
            TodoItem found = TodoNumbers.Number(given) is { } number
                ? items.Values.FirstOrDefault(item => item.Number == number) ?? throw NotFound("t" + number.ToString(CultureInfo.InvariantCulture), one)
                : TodoItemId.TryParse(given, out TodoItemId parsed)
                    ? items.GetValueOrDefault(parsed) ?? throw NotFound(TodoNumbers.Printable(given), one)
                    : throw new ToolException(ErrorCodes.ToolArgumentsInvalid, $"'{TodoNumbers.Printable(given)}' is not a to-do id: ids look like t1." + NewItem(one) + Choices());
            if (one.MatchText is { } selectedTitle && !string.Equals(found.Text, selectedTitle, StringComparison.Ordinal) && !string.Equals(found.Text, AsWritten(selectedTitle), StringComparison.Ordinal) && !PlanProgress.SameCut(found.Text, AsWritten(selectedTitle)))
            {
                throw new ToolException(
                    ErrorCodes.PreconditionViolated,
                    $"Item {TodoNumbers.Short(found)} has title '{found.Text}', which does not exactly match match_text '{selectedTitle}'. Send one selector or an agreeing id and match_text pair." + Choices());
            }

            return found;
        }

        string title = one.MatchText
            ?? throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "op update needs id or match_text.");
        TodoItem[] matches = [.. items.Values
            .Where(item => string.Equals(item.Text, title, StringComparison.Ordinal))
            .OrderBy(static item => item.Position)];
        if (matches.Length == 0 && !string.Equals(AsWritten(title), title, StringComparison.Ordinal))
        {
            matches = [.. items.Values.Where(item => string.Equals(item.Text, AsWritten(title), StringComparison.Ordinal)).OrderBy(static item => item.Position)];
        }

        if (matches.Length == 0)
        {
            matches = [.. items.Values.Where(item => PlanProgress.SameCut(item.Text, AsWritten(title))).OrderBy(static item => item.Position)];
        }

        return matches.Length switch
        {
            1 => matches[0],
            0 => throw new ToolException(ErrorCodes.EntityNotFound, $"No to-do has the exact title '{title}'." + IdAsTitle(title) + Choices()),
            _ => throw new ToolException(ErrorCodes.PreconditionViolated, $"More than one to-do has the exact title '{title}'. Use one id; matching choices: " + string.Join(", ", matches.Select(Choice)) + "."),
        };
    }

    /// <summary>
    /// A title as the tail shows it, written back as the item holds it (2026-12-11): the tail writes every <c>&lt;</c>, <c>&gt;</c> and
    /// <c>&amp;</c> of text as an entity, so that no text opens or closes a section of it, and the todo tool's answers show the title as it
    /// is. A model copied a title from the tail into match_text and was refused (the trial of candidate fe09a90). Taken only when no title
    /// is the text exactly, so a title that holds an entity itself is still found by it.
    /// </summary>
    private static string AsWritten(string title) =>
        title.Replace("&lt;", "<", StringComparison.Ordinal).Replace("&gt;", ">", StringComparison.Ordinal).Replace("&amp;", "&", StringComparison.Ordinal);

    /// <summary>An id that names no item of the list, said with the items that are open.</summary>
    private ToolException NotFound(string id, Wanted one) => new(ErrorCodes.EntityNotFound, $"The list has no item {id}." + NewItem(one) + Choices());

    /// <summary>For an item with text whose id names nothing (2026-12-10: a model made up d1 for a new item), how to add it instead.</summary>
    private static string NewItem(Wanted one) =>
        one.Text is not null && one.MatchText is null ? " To add it as a new item, send it without id: the list gives each new item its id." : string.Empty;

    /// <summary>For a match_text that is an id rather than a title (2026-12-10: match_text "t2"), what it is and what to send.</summary>
    private static string IdAsTitle(string title) =>
        TodoNumbers.Number(title) is null ? string.Empty : $" '{TodoNumbers.Printable(title)}' is an id, not a title: send it as id to change that item, or leave match_text out to add a new item.";

    /// <summary>The active work a failed update can safely show as candidates.  The list is bounded by the journal's own live-item limit.</summary>
    private string Choices()
    {
        TodoItem[] active = [.. _items.Values
            .Where(static item => item.Status is TodoStatus.Open or TodoStatus.InProgress)
            .OrderBy(static item => item.Position)];
        return active.Length == 0
            ? " There are no open or in-progress to-dos."
            : " The open to-dos: " + string.Join("; ", active.Select(Choice)) + ".";
    }

    private static string Choice(TodoItem item) => $"{TodoNumbers.Short(item)} [{CognitionJson.Word(item.Status)}] {item.Text.ReplaceLineEndings(" ").Trim()}";

    /// <summary>Writes the change of one item; an item set in progress first moves the one that was back to open.</summary>
    private void Set(TodoItemId id, string? text, TodoStatus? status, int? position)
    {
        if (status == TodoStatus.InProgress && _busy is { } busy && busy != id)
        {
            _events.Add(new TodoUpdated(busy, Status: TodoStatus.Open));
            _items[busy] = _items[busy] with { Status = TodoStatus.Open };
            _touched.Add(busy);
        }

        if (status == TodoStatus.InProgress)
        {
            _busy = id;
        }
        else if (status is not null && _busy == id)
        {
            _busy = null;
        }

        _events.Add(new TodoUpdated(id, text, status, position));
        TodoItem item = _items[id];
        _items[id] = item with { Text = text ?? item.Text, Status = status ?? item.Status, Position = position ?? item.Position };
    }

    /// <summary>
    /// What the call asks, item by item: its one item's members, which do what the op says (<paramref name="adding"/>), then each of
    /// <c>items</c>, taken by its own shape whichever op the call names (2026-12-10): one with an id or match_text changes that item,
    /// and one with neither is a new item.
    /// </summary>
    private static List<Wanted> Wants(JsonElement arguments, bool adding)
    {
        var wanted = new List<Wanted>();
        if (arguments.TryGetProperty("id", out _) || arguments.TryGetProperty("match_text", out _) || arguments.TryGetProperty("text", out _))
        {
            wanted.Add(One(arguments, arguments.TryGetProperty("position", out JsonElement position) && position.ValueKind == JsonValueKind.Number ? position.GetInt32() : null, adding));
        }

        // An item of items has no position (the schema gives it none): a batch keeps its order from the call's own position.
        if (arguments.TryGetProperty("items", out JsonElement items) && items.ValueKind == JsonValueKind.Array)
        {
            wanted.AddRange(items.EnumerateArray()
                .Where(static item => item.ValueKind == JsonValueKind.Object)
                .Select(static item => One(item, null, adds: !item.TryGetProperty("id", out _) && !item.TryGetProperty("match_text", out _))));
        }

        return wanted;
    }

    private static Wanted One(JsonElement item, int? position, bool adds) => new(
        Text(item, "id"),
        Text(item, "match_text"),
        Text(item, "text"),
        CognitionJson.Parse<TodoStatus>(Text(item, "status")),
        position,
        adds);

    private static bool Closed(TodoStatus? status) => status is TodoStatus.Done or TodoStatus.Cancelled;

    private static string? Text(JsonElement arguments, string name) =>
        arguments.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>One item a call asks for: a durable id or exact-title selector for an update, and what it gives.</summary>
    private sealed record Wanted(string? Id, string? MatchText, string? Text, TodoStatus? Status, int? Position, bool Adds);
}
