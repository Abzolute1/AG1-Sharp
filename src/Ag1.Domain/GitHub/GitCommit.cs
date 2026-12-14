namespace Ag1.Domain.GitHub;

/// <summary>One commit as the Host read it from the commit object's own bytes, whose name it checked (GitHub stage 2).</summary>
/// <param name="Id">The commit's name, 40 lower-case hex digits.</param>
/// <param name="Parents">Its parents' names, in order.</param>
/// <param name="Subject">The first line of its message.</param>
/// <param name="Author">Its author's name and address as the commit records them.</param>
public sealed record GitCommit(string Id, IReadOnlyList<string> Parents, string Subject, string Author);
