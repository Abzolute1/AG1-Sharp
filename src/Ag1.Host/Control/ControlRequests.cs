using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Host.Pipes;
using Ag1.Host.Sessions;
using Ag1.Journal;
using Ag1.Journal.Rows;
using Ag1.Kernel.Sessions;

namespace Ag1.Host.Control;

/// <summary>
/// <c>workspace.grant</c>, <c>workspace.revoke</c> and <c>policy.set</c> (design spec P3.5 batch 3, S-P3-28,
/// SI-11): each is shown to the owner who asked, as exactly what will be applied, and applied only with the
/// approval spent in the journal with the change. A grant is prepared before the question and checked again
/// before it is applied; a revoke's approval is spent before the entries are removed; a policy change is read in
/// full first and written as one batch, and one that alters nothing asks nothing.
/// </summary>
internal sealed class ControlRequests
{
    private readonly HostControl _control;
    private readonly IWorkspaceGrantStore _grants;
    private readonly JournalReader _reader;
    private readonly SessionDirectory _sessions;
    private readonly IIdSource _ids;
    private readonly Func<WorkspaceId, CancellationToken, Task> _revoke;

    public ControlRequests(HostControl control, IWorkspaceGrantStore grants, JournalReader reader, SessionDirectory sessions, IIdSource ids, Func<WorkspaceId, CancellationToken, Task> revoke)
    {
        _control = control;
        _grants = grants;
        _reader = reader;
        _sessions = sessions;
        _ids = ids;
        _revoke = revoke;
    }

    /// <summary>The access level as <c>policy.set</c>, <c>session.create</c> and <c>session.mode.set</c> spell it, the older names included.</summary>
    /// <exception cref="Ag1Exception">The name is no level.</exception>
    public static SessionMode ModeOf(string name) =>
        SessionModes.Parse(name) ?? throw new Ag1Exception(ErrorCodes.TextMalformed, "An access level is standard, full-access or locked-down.");

    /// <summary>
    /// Grants a folder the owner opened. In Standard and Full access the owner's opening it is the consent, and nothing more is asked
    /// (2026-12-03); in Locked down, and in the older modes, the owner is shown exactly what will be granted and asked, as before.
    /// The refusal list applies in every level.
    /// </summary>
    public async Task<WorkspaceInfoBody> GrantAsync(ClientConnection from, string directory, CancellationToken cancellationToken)
    {
        GrantPlan plan = await _grants.PrepareGrantAsync(directory, cancellationToken).ConfigureAwait(false);
        PolicyDocument policy = await PolicyStore.ReadAsync(_reader, cancellationToken).ConfigureAwait(false);
        if (policy.Mode is SessionMode.Standard or SessionMode.FullAccess)
        {
            var opened = new GrantProgressEvents(from, plan.WorkspaceId);
            WorkspaceGrant applied = await _grants.ApplyGrantAsync(plan, consumption: null, opened, cancellationToken).ConfigureAwait(false);
            await opened.FlushAsync().ConfigureAwait(false);
            return new WorkspaceInfoBody(applied.WorkspaceId, applied.RootPath);
        }

        var action = new ControlAction(
            ApprovalSubjects.WorkspaceGrant,
            StreamId.ForWorkspace(plan.WorkspaceId),
            ControlDigests.Grant(plan),
            await CurrentPolicyAsync(cancellationToken).ConfigureAwait(false),
            [
                new ApprovalField("Directory", plan.RootPath),
                new ApprovalField("Identity", string.Create(CultureInfo.InvariantCulture, $"volume serial {plan.VolumeSerial:x16}, file id {plan.FileId:x32}"), Detail: true),
                new ApprovalField("Access", "The read-only tier (T1) may then read every file in this directory; the write tier (T2) may also create, change and delete files in it."),
            ]);
        ControlConsumption approved = await _control.AskAsync(from, action, cancellationToken).ConfigureAwait(false);
        try
        {
            // How far the grant has come goes to the connection that asked, as events it can show (audit 2026-12-02, C7).
            var progress = new GrantProgressEvents(from, plan.WorkspaceId);
            WorkspaceGrant grant = await _grants.ApplyGrantAsync(plan, approved, progress, cancellationToken).ConfigureAwait(false);
            await progress.FlushAsync().ConfigureAwait(false);
            return new WorkspaceInfoBody(grant.WorkspaceId, grant.RootPath);
        }
        catch (Exception failed) when (failed is Ag1Exception or OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            bool swapped = failed is Ag1Exception { Code: var code } && code == ErrorCodes.ApprovalStale;
            await _control.AbandonAsync(action.Stream, approved, swapped ? VoidReason.WorkspaceMutated : VoidReason.OperationCancelled).ConfigureAwait(false);
            throw;
        }
    }

    public async Task RevokeAsync(ClientConnection from, WorkspaceId workspaceId, CancellationToken cancellationToken)
    {
        WorkspaceGrant grant = await _grants.FindAsync(workspaceId, cancellationToken).ConfigureAwait(false)
            ?? throw new ContainmentException(ErrorCodes.GrantNotFound, $"Workspace {workspaceId} has no active grant.");
        IReadOnlyList<SessionRow> sessions = await _reader.ListSessionsAsync(cancellationToken).ConfigureAwait(false);
        int open = sessions.Count(row => row.WorkspaceId == workspaceId && row.State != SessionState.Closed);
        var action = new ControlAction(
            ApprovalSubjects.WorkspaceRevoke,
            StreamId.ForWorkspace(workspaceId),
            ControlDigests.Revoke(workspaceId, grant.RootPath),
            await CurrentPolicyAsync(cancellationToken).ConfigureAwait(false),
            [
                new ApprovalField("Workspace", workspaceId.ToString()),
                new ApprovalField("Directory", grant.RootPath),
                new ApprovalField("Sessions", open == 0 ? "No session of this workspace is open." : string.Create(CultureInfo.InvariantCulture, $"{open} session(s) of this workspace are open; none can work in it afterwards.")),
            ]);
        ControlConsumption approved = await _control.AskAsync(from, action, cancellationToken).ConfigureAwait(false);
        try
        {
            // Journal first: the approval is spent in its own batch before any entry is removed.
            await _control.ConsumeAloneAsync(action.Stream, approved, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is Ag1Exception or OperationCanceledException)
        {
            await _control.AbandonAsync(action.Stream, approved, VoidReason.OperationCancelled).ConfigureAwait(false);
            throw;
        }

        await _revoke(workspaceId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// What a new session with its own <paramref name="mode"/> starts with (revision 19, B-P3-07; revision 26): its id,
    /// chosen now, and for a mode looser than the policy's the owner's approval, spent alone on the workspace's stream
    /// before the session is created. A stricter mode, or the policy's own, asks nothing.
    /// </summary>
    /// <exception cref="Ag1Exception"><c>AG1-IPC-004</c>: a looser mode from an automation connection.</exception>
    public async Task<SessionStart> SessionStartAsync(ClientConnection from, WorkspaceId workspaceId, SessionMode mode, CancellationToken cancellationToken)
    {
        PolicyDocument policy = await PolicyStore.ReadAsync(_reader, cancellationToken).ConfigureAwait(false);
        SessionId sessionId = SessionId.New(_ids);
        if (!SessionModes.IsLooser(mode, policy.Mode))
        {
            return new SessionStart(sessionId, mode);
        }

        if (!from.IsOwner)
        {
            throw new Ag1Exception(
                ErrorCodes.RoleNotPermitted,
                $"A session's mode looser than the policy's ({ModeName(mode)} over {ModeName(policy.Mode)}) is chosen only by an owner, who is asked; this connection is {from.Role}.");
        }

        WorkspaceGrant grant = await _grants.FindAsync(workspaceId, cancellationToken).ConfigureAwait(false)
            ?? throw new Ag1Exception(ErrorCodes.EntityNotFound, $"Workspace {workspaceId} is not granted.");
        var action = new ControlAction(
            ApprovalSubjects.SessionMode,
            StreamId.ForWorkspace(workspaceId),
            ControlDigests.ModeForSession(sessionId, workspaceId, mode, policy.Revision),
            policy.Revision,
            [
                new ApprovalField("Mode", $"{ModeName(mode)} for this session only; the policy's mode stays {ModeName(policy.Mode)}"),
                new ApprovalField("Allows", Allows(mode)),
                new ApprovalField("Workspace", grant.RootPath),
                new ApprovalField("Session", sessionId.ToString(), Detail: true),
            ]);
        ControlConsumption approved = await _control.AskAsync(from, action, cancellationToken).ConfigureAwait(false);
        try
        {
            await _control.ConsumeAloneAsync(action.Stream, approved, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is Ag1Exception or OperationCanceledException)
        {
            await _control.AbandonAsync(action.Stream, approved, VoidReason.OperationCancelled).ConfigureAwait(false);
            throw;
        }

        return new SessionStart(sessionId, mode, approved.ApprovalId);
    }

    /// <summary>
    /// Changes the policy as one batch after the owner's approval; answers once every approval the change voids
    /// is journaled, with <c>voided</c> (revision 19, S-P3-24).
    /// </summary>
    public async Task<PolicyBody> SetPolicyAsync(ClientConnection from, PolicySetBody body, CancellationToken cancellationToken)
    {
        // Every part is read before anything is asked or written.
        var change = new PolicyChange(
            body.Mode is { } mode ? ModeOf(mode) : null,
            [.. (body.Remove ?? []).Select(UiMessages.ReadRule)],
            [.. (body.Add ?? []).Select(UiMessages.ReadRule)],
            [.. (body.RemoveEgress ?? []).Select(UiMessages.ReadEgress)],
            [.. (body.AddEgress ?? []).Select(UiMessages.ReadEgress)],
            body.HelloRequired);
        (PolicyDocument before, _) = await PolicyStore.LoadAsync(_reader, cancellationToken).ConfigureAwait(false);
        (PolicyDocument after, IReadOnlyList<EventPayload> events) = PolicyStore.Plan(before, change);
        if (events.Count == 0)
        {
            return UiMessages.ToBody(before) with { Voided = 0 };
        }

        int waiting = await _reader.CountWaitingApprovalsAsync(cancellationToken).ConfigureAwait(false);
        var action = new ControlAction(
            ApprovalSubjects.PolicySet,
            StreamId.Policy,
            ControlDigests.PolicySet(before.Revision, change, after.Revision),
            before.Revision,
            PolicyFields(before, change, after, waiting));
        ControlConsumption approved = await _control.AskAsync(from, action, cancellationToken).ConfigureAwait(false);
        try
        {
            await _control.AppendAsync(StreamId.Policy, [new ApprovalControlConsumed(approved.ApprovalId, approved.ActionDigest), .. events], cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is Ag1Exception or OperationCanceledException)
        {
            bool stale = failed is Ag1Exception { Code: var code } && code == ErrorCodes.ApprovalStale;
            await _control.AbandonAsync(StreamId.Policy, approved, stale ? VoidReason.PolicyChanged : VoidReason.OperationCancelled).ConfigureAwait(false);
            throw;
        }

        // Every waiting approval of a running turn, and every host-control question asked under the policy before,
        // is voided before the answer (revision 19, S-P3-24).
        int voided = await _sessions.PolicyChangedAsync(after).ConfigureAwait(false) + await _control.PolicyChangedAsync(after.Revision).ConfigureAwait(false);
        return UiMessages.ToBody(after) with { Voided = voided };
    }

    private static string Describe(PolicyRule rule) =>
        rule.Predicates.Count == 0
            ? $"{rule.Tool}, always"
            : $"{rule.Tool} when " + string.Join(" and ", rule.Predicates.Select(static one => $"{one.Argument} {(one.Kind == PredicateKind.Prefix ? "starts with" : "is")} '{one.Value}'"));

    private static string ModeName(SessionMode mode) => UiMessages.ModeName(mode);

    /// <summary>What a level lets a session do without asking (§7.6, the mode table; <see cref="AccessLevels"/>).</summary>
    internal static string Allows(SessionMode mode) => mode switch
    {
        SessionMode.FullAccess => "Nothing is asked except writing to a service as you. A command the sandbox blocks runs again with your own rights: it can read and change anything your account can, and reach the network.",
        SessionMode.Standard => "Edits and commands inside the folder run without asking, contained. The network, protected files and running a blocked command with your own rights still ask.",
        SessionMode.Autonomous => "Writing files in the workspace and running commands in the write tier happen without asking; the fixed rules and every host-control action still ask.",
        _ => "Reading the workspace happens without asking; writing files and running commands in the write tier are asked about.",
    };

    /// <summary>The mode before and after, each part in full, the revisions, and what the change voids.</summary>
    private static List<ApprovalField> PolicyFields(PolicyDocument before, PolicyChange change, PolicyDocument after, int waiting)
    {
        var fields = new List<ApprovalField>
        {
            new("Mode", before.Mode == after.Mode ? $"{ModeName(before.Mode)}, unchanged" : $"from {ModeName(before.Mode)} to {ModeName(after.Mode)}"),
        };
        fields.AddRange(change.RemoveRules.Select(static rule => new ApprovalField("Rule removed", Describe(rule))));
        fields.AddRange(change.AddRules.Select(static rule => new ApprovalField("Rule added", Describe(rule))));
        fields.AddRange(change.RemoveEgress.Select(static entry => new ApprovalField("Egress removed", entry.Origin)));
        fields.AddRange(change.AddEgress.Select(static entry => new ApprovalField("Egress added", entry.Origin)));
        if (before.HelloRequired != after.HelloRequired)
        {
            fields.Add(new ApprovalField(
                "Windows Hello",
                after.HelloRequired
                    ? "From now on, approving an action outside containment or a change of the Host's settings also asks for Windows Hello, in the desktop only. While Windows Hello cannot be used, such approvals are refused."
                    : "No longer asked: approvals return to the dialog's own rules."));
        }
        fields.Add(new ApprovalField("Revision", $"from {before.Revision} to {after.Revision}"));
        fields.Add(new ApprovalField(
            "Waiting approvals",
            waiting == 0 ? "None; the change voids nothing." : string.Create(CultureInfo.InvariantCulture, $"{waiting} approval(s) waiting now are voided by the change.")));
        return fields;
    }

    private async Task<PolicyRevision> CurrentPolicyAsync(CancellationToken cancellationToken) =>
        (await PolicyStore.ReadAsync(_reader, cancellationToken).ConfigureAwait(false)).Revision;
}
