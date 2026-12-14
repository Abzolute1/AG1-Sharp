using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Kernel;

namespace Ag1.Host.Agents;

/// <summary>
/// The agents settings of the Host's sessions (parallel subagents of 2026-12-03), kept in <c>agents.json</c> in the data folder: the
/// agents limit of new sessions, 4 until the owner sets another, and each session's own limit and Ultra switch; and whether sessions load
/// the project's instructions (2026-12-10), on until the owner turns them off. Read once and written
/// whole, then moved into place, so that a reader never sees half of it; a file that cannot be read is as if nothing had been set, and
/// the next change writes it again. Without a data folder the settings live in memory only. Thread-safe.
/// </summary>
internal sealed class AgentSettings
{
    private readonly Lock _gate = new();
    private readonly string? _path;
    private AgentsFileBody? _file;

    /// <summary>
    /// The Kernel options of every session of the Host: goals carried on, decision cards offered, and the offer to plan a large goal
    /// first as <paramref name="agents"/>, the settings kept in <paramref name="dataDirectory"/>, say when a goal starts (2026-12-11), and
    /// the owner's "Approval cards" as they say when a question is asked (2026-12-13), by the sessions and by <paramref name="control"/>.
    /// </summary>
    public static KernelOptions HostKernel(byte[] boundaryKey, string? dataDirectory, out AgentSettings agents, Control.HostControl? control = null)
    {
        var settings = new AgentSettings(dataDirectory);
        agents = settings;
        Func<bool> small = () => settings.SmallApprovals;
        control?.SmallApprovals = small;
        return new KernelOptions(boundaryKey) { ContinueGoals = true, OffersDecisions = true, OffersPlanFirst = () => settings.PlanOffer, SmallApprovals = small };
    }

    /// <summary>Settings kept in <paramref name="dataDirectory"/>; in memory only when it is null.</summary>
    public AgentSettings(string? dataDirectory) => _path = dataDirectory is null ? null : Path.Combine(dataDirectory, "agents.json");

    /// <summary>The agents limit of new sessions.</summary>
    public int Default
    {
        get
        {
            lock (_gate)
            {
                return File().Agents ?? AgentMethods.DefaultAgents;
            }
        }
    }

    /// <summary>Whether new sessions whose model offers Ultra start with it on (2026-12-03); off until the owner turns it on.</summary>
    public bool DefaultUltra
    {
        get
        {
            lock (_gate)
            {
                return File().Ultra == true;
            }
        }
    }

    /// <summary>Sets whether new sessions whose model offers Ultra start with it on; sessions that exist keep their own switch.</summary>
    public void SetDefaultUltra(bool on)
    {
        lock (_gate)
        {
            Write(File() with { Ultra = on ? true : null });
        }
    }

    /// <summary>
    /// Whether sessions give the model the project's standing instructions from their folder (2026-12-10): on until the owner turns it
    /// off; a change applies to every session from its next turn.
    /// </summary>
    public bool Instructions
    {
        get
        {
            lock (_gate)
            {
                return File().Instructions != false;
            }
        }
    }

    /// <summary>
    /// Whether the owner's start of a large goal that is not plan first is answered with the harness's offer to plan it first (2026-12-11):
    /// on until the owner turns it off; a change applies to the next goal started.
    /// </summary>
    public bool PlanOffer
    {
        get
        {
            lock (_gate)
            {
                return File().PlanOffer != false;
            }
        }
    }

    /// <summary>
    /// Whether the owner's "Approval cards" is Small (the owner's decision of 2026-12-13): one line, details a click away, approved from
    /// there; Small until the owner chooses Full, everything on the card before they can approve. A change applies to the next question.
    /// </summary>
    public bool SmallApprovals => Read(static file => !string.Equals(file.ApprovalCards, ApprovalCards.Full, StringComparison.Ordinal));

    /// <summary>Sets "Approval cards" to <paramref name="cards"/>, <see cref="ApprovalCards.Small"/> or <see cref="ApprovalCards.Full"/>.</summary>
    /// <exception cref="Ag1Exception">It is neither.</exception>
    public void SetApprovalCards(string cards)
    {
        if (!ApprovalCards.IsKnown(cards))
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, "Approval cards are small or full.");
        }

        lock (_gate)
        {
            Write(File() with { ApprovalCards = string.Equals(cards, ApprovalCards.Full, StringComparison.Ordinal) ? ApprovalCards.Full : null });
        }
    }

    /// <summary>Turns the offer to plan a large goal first on or off, for every session.</summary>
    public void SetPlanOffer(bool on)
    {
        lock (_gate)
        {
            Write(File() with { PlanOffer = on ? null : false });
        }
    }

    /// <summary>Turns the project's instructions on or off for every session, from each one's next turn.</summary>
    public void SetInstructions(bool on)
    {
        lock (_gate)
        {
            Write(File() with { Instructions = on ? null : false });
        }
    }

    /// <summary>Whether sessions give the model the entries kept about the owner (2026-12-12): on until the owner turns it off.</summary>
    public bool OwnerMemory => Read(static file => file.OwnerMemory != false);

    /// <summary>Whether sessions give the model what is kept about their folder (2026-12-12): on until the owner turns it off.</summary>
    public bool FolderMemory => Read(static file => file.FolderMemory != false);

    /// <summary>Turns memories about the owner, or notes about folders, on or off for every session, from each one's next turn.</summary>
    public void SetMemory(bool? owner, bool? folders)
    {
        lock (_gate)
        {
            AgentsFileBody file = File();
            Write(file with
            {
                OwnerMemory = owner is { } on ? (on ? null : false) : file.OwnerMemory,
                FolderMemory = folders is { } open ? (open ? null : false) : file.FolderMemory,
            });
        }
    }

    private T Read<T>(Func<AgentsFileBody, T> read)
    {
        lock (_gate)
        {
            return read(File());
        }
    }

    /// <summary>The session's own limit, null when it follows the default, and whether its Ultra switch is on.</summary>
    public (int? Agents, bool Ultra) Of(SessionId session)
    {
        lock (_gate)
        {
            return File().Sessions?.GetValueOrDefault(session.ToString()) is { } own ? (own.Agents, own.Ultra == true) : (null, false);
        }
    }

    /// <summary>
    /// <paramref name="options"/> with the session's limit, where <paramref name="ultraOffered"/> its Ultra switch, and whether memories
    /// about the owner and notes about the folder are given as the owner set them now.
    /// </summary>
    public KernelOptions Apply(SessionId session, KernelOptions options, bool ultraOffered)
    {
        (int? own, bool ultra) = Of(session);
        return options with { Agents = own ?? Default, Ultra = ultra && ultraOffered, OwnerMemory = OwnerMemory, FolderMemory = FolderMemory };
    }

    /// <summary>Sets the agents limit of new sessions.</summary>
    /// <exception cref="Ag1Exception">The limit is outside 1 to 16.</exception>
    public void SetDefault(int agents)
    {
        Check(agents);
        lock (_gate)
        {
            Write(File() with { Agents = agents });
        }
    }

    /// <summary>Changes a session's own limit, its following of the default, or its Ultra switch; what is null stays.</summary>
    /// <exception cref="Ag1Exception">The limit is outside 1 to 16.</exception>
    public void SetSession(SessionId session, int? agents, bool followDefault, bool? ultra)
    {
        if (agents is { } limit)
        {
            Check(limit);
        }

        lock (_gate)
        {
            AgentsFileBody file = File();
            var sessions = new Dictionary<string, SessionAgents>(file.Sessions ?? new Dictionary<string, SessionAgents>(StringComparer.Ordinal), StringComparer.Ordinal);
            SessionAgents had = sessions.GetValueOrDefault(session.ToString()) ?? new SessionAgents();
            SessionAgents now = had with
            {
                Agents = followDefault ? null : agents ?? had.Agents,
                Ultra = ultra is { } on ? (on ? true : null) : had.Ultra,
            };
            if (now == new SessionAgents())
            {
                sessions.Remove(session.ToString());
            }
            else
            {
                sessions[session.ToString()] = now;
            }

            Write(file with { Sessions = sessions.Count == 0 ? null : sessions });
        }
    }

    private static void Check(int agents)
    {
        if (agents is < AgentMethods.MinAgents or > AgentMethods.MaxAgents)
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, $"The agents limit is {AgentMethods.MinAgents} to {AgentMethods.MaxAgents}.");
        }
    }

    /// <summary>The file as it stands, read the first time it is needed.</summary>
    private AgentsFileBody File()
    {
        if (_file is { } known)
        {
            return known;
        }

        _file = new AgentsFileBody(AgentsFileBody.CurrentVersion);
        if (_path is null || !System.IO.File.Exists(_path))
        {
            return _file;
        }

        try
        {
            AgentsFileBody? read = JsonSerializer.Deserialize(System.IO.File.ReadAllBytes(_path), AgentsJsonContext.Default.AgentsFileBody);
            if (read is { Version: AgentsFileBody.CurrentVersion } && (read.Agents is null or (>= AgentMethods.MinAgents and <= AgentMethods.MaxAgents)))
            {
                _file = read;
            }
        }
        catch (Exception unreadable) when (unreadable is JsonException or IOException or UnauthorizedAccessException)
        {
            // The Host's own record: what cannot be read is as if nothing had been set, and the next change writes it again.
        }

        return _file;
    }

    private void Write(AgentsFileBody file)
    {
        if (_path is not null)
        {
            string temporary = _path + ".new";
            System.IO.File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(file, AgentsJsonContext.Default.AgentsFileBody));
            System.IO.File.Move(temporary, _path, overwrite: true);
        }

        _file = file;
    }
}
