namespace Ag1.Tools.Data;

/// <summary>One entry of a listing: its path below the listed directory, its kind (<c>file</c>, <c>dir</c> or <c>link</c>) and, for a file, its size.</summary>
public sealed record LsEntry(string Name, string Kind, long Size);
