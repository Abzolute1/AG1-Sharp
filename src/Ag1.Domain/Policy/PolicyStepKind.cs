namespace Ag1.Domain.Policy;

/// <summary>What one step of a <see cref="PolicyChange"/> does.</summary>
public enum PolicyStepKind
{
    /// <summary>Never a step.</summary>
    None = 0,

    /// <summary>The mode changes.</summary>
    Mode,

    /// <summary>A rule is taken away.</summary>
    RemoveRule,

    /// <summary>A rule is added.</summary>
    AddRule,

    /// <summary>An egress entry is taken off the list.</summary>
    RemoveEgress,

    /// <summary>An egress entry is put on the list.</summary>
    AddEgress,

    /// <summary>Windows Hello becomes required or stops being required (C36).</summary>
    Hello,
}
