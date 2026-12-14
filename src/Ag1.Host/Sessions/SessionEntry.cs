using Ag1.Kernel.Sessions;

namespace Ag1.Host.Sessions;

/// <summary>A session the Host has loaded: its actor and the approver that speaks for the connections attending it.</summary>
internal sealed record SessionEntry(SessionActor Actor, RemoteApprovalPresenter Presenter);
