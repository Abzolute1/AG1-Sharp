namespace Ag1.Security.Windows.Launching;

/// <summary>The directories inside a session's scratch directory that stand in for the user's own.</summary>
/// <param name="Root">The scratch directory; the child's current directory.</param>
/// <param name="Profile">Stands in for <c>%USERPROFILE%</c> and <c>%HOME%</c>.</param>
/// <param name="Roaming">Stands in for <c>%APPDATA%</c>.</param>
/// <param name="Local">Stands in for <c>%LOCALAPPDATA%</c>.</param>
/// <param name="Temp">Stands in for <c>%TEMP%</c> and <c>%TMP%</c>.</param>
internal sealed record ScratchDirectories(string Root, string Profile, string Roaming, string Local, string Temp);
