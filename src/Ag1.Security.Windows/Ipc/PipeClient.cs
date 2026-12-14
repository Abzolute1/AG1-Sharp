namespace Ag1.Security.Windows.Ipc;

/// <summary>The process at the other end of a pipe connection, as the operating system reports it.</summary>
/// <param name="ProcessId">The process that opened the client end.</param>
/// <param name="ImagePath">The full path of that process's executable.</param>
/// <param name="SessionId">The logon session the process runs in; 0 is the services session.</param>
public sealed record PipeClient(int ProcessId, string ImagePath, int SessionId);
