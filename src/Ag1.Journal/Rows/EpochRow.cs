using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;

namespace Ag1.Journal.Rows;

/// <summary>One row of the <c>epochs</c> table: one writer lifetime.</summary>
public sealed record EpochRow(
    Epoch Epoch,
    EpochState State,
    DateTimeOffset OpenedUtc,
    DateTimeOffset? ClosedUtc,
    int HostPid,
    string HostVersion,
    Seq FirstSeq,
    Seq? LastSeq);
