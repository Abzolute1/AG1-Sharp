namespace Ag1.Security.Windows.Launching;

/// <summary>
/// The name and email a container's commits carry when the user's own git configuration gives none (GitHub stage 2): the connected GitHub
/// account's name and its no-reply address. The user's own, and a repository's, always come first.
/// </summary>
/// <param name="Name">The name.</param>
/// <param name="Email">The email.</param>
public sealed record GitIdentity(string Name, string Email);
