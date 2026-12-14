using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Tests.Sessions;

/// <summary>
/// The sources a session's taint came from, as its record keeps them for an approver (plan revision 83,
/// design notes C28): distinct, in order, at most eight, each cut; nothing decides on them.
/// </summary>
public sealed class TaintSourceTests
{
    [Fact]
    public void The_record_keeps_the_distinct_sources_in_order_at_most_eight_each_cut()
    {
        var record = new SessionRecord(new SessionId(1));
        Assert.Empty(record.TaintSources);

        record.Apply(new SessionTainted("web:https://a.example"));
        record.Apply(new SessionTainted("file:outside-workspace"));
        record.Apply(new SessionTainted("web:https://a.example"));
        record.Apply(new SessionTainted("web:" + new string('x', TaintSourceList.MaxLength + 20)));
        for (int index = 0; index < 10; index++)
        {
            record.Apply(new SessionTainted("web:https://n" + index + ".example"));
        }

        Assert.True(record.Tainted);
        Assert.Equal(TaintSourceList.Max, record.TaintSources.Count);
        Assert.Equal(["web:https://a.example", "file:outside-workspace"], record.TaintSources.Take(2), StringComparer.Ordinal);
        Assert.Equal(TaintSourceList.MaxLength, record.TaintSources[2].Length);
        Assert.Equal("web:https://n4.example", record.TaintSources[^1]);
    }
}
