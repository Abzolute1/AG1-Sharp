using Ag1.Domain.Ids;
using Ag1.Host.Sessions;

namespace Ag1.Host.Events;

/// <summary>What <c>session.list</c> adds to the journal's rows: who is asking, who is busy, the owner's labels, and whether archived ones are listed.</summary>
/// <param name="Asking">Whether a question of a session waits for an owner.</param>
/// <param name="Busy">Whether a turn the Host was sent for a session has not ended.</param>
/// <param name="Labels">The owner's labels of a session.</param>
/// <param name="IncludeArchived">Whether archived sessions are listed too.</param>
/// <param name="IncludeDeleted">Whether deleted sessions are listed too, as only the retention plan lists them.</param>
/// <param name="Agents">A session's agents limit, running subagents and Ultra switch (parallel subagents of 2026-12-03); null leaves them out.</param>
/// <param name="Folders">The folder of each granted workspace, for its Git branch (2026-12-03); null leaves the branch out.</param>
/// <param name="Asked">
/// The plan or approval a session waits on, with what it is (2026-12-11); with it, the list also says which offer or decision card waits
/// for the owner, read from the journal. Null leaves both out.
/// </param>
internal sealed record SessionListView(Func<SessionId, bool> Asking, Func<SessionId, bool> Busy, Func<SessionId, SessionLabel> Labels, bool IncludeArchived, bool IncludeDeleted = false, Func<SessionId?, Ag1.Contracts.Ipc.SessionSettingsBody>? Agents = null, IReadOnlyDictionary<WorkspaceId, string>? Folders = null, Func<SessionId, (string Kind, string For)?>? Asked = null);
