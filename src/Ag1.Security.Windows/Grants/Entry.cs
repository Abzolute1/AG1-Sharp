using System.Security.AccessControl;

namespace Ag1.Security.Windows.Grants;

/// <summary>One allow entry to add: the SID, its rights, and how it is inherited.</summary>
/// <param name="Sid">The SID it allows.</param>
/// <param name="Rights">What it allows.</param>
/// <param name="Inheritance">Which objects below inherit it.</param>
/// <param name="Propagation">Whether it applies to the object itself, and how far it is inherited.</param>
internal sealed record Entry(string Sid, FileSystemRights Rights, InheritanceFlags Inheritance, PropagationFlags Propagation);
