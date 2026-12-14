namespace Ag1.Journal.Rows;

/// <summary>Whether a workspace or toolchain grant is in force.</summary>
public enum GrantState
{
    /// <summary>The grant is in force.</summary>
    Active = 0,

    /// <summary>The grant was revoked.</summary>
    Revoked,
}
