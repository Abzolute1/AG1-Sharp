using Ag1.Cli.Hosting;
using Ag1.Cli.Terminal;

namespace Ag1.Cli;

/// <summary>What a command needs from its surroundings.</summary>
/// <param name="Terminal">Where it reads and writes.</param>
/// <param name="Connector">How it reaches the Host.</param>
/// <param name="Offline">Whether <c>AG1S_OFFLINE=1</c>: transcripts and approval scripts exist, and nothing reaches a provider.</param>
/// <param name="BuildId">This client's build.</param>
/// <param name="Time">The clock.</param>
/// <param name="Machine">What <c>ag1s setup</c> changes outside its files; null for the current user's Windows (plan revision 123, H2).</param>
/// <param name="LogDirectory">The folder of the Host's log, which <c>ag1s host logs</c> reads (audit 2026-12-02, P4); null when unknown.</param>
/// <param name="Folder">The folder a command works in when none is named (audit 2026-12-02, P12); null for the process's current folder.</param>
/// <param name="HeadlessOwner">
/// Whether AG1-dev's supervised runner asks the Host for the owner role without an interactive console; never for the user's own
/// default data directory (<see cref="Program.HeadlessOwner"/>).
/// </param>
internal sealed record CliContext(ITerminal Terminal, IHostConnector Connector, bool Offline, string BuildId, TimeProvider Time, Setup.ISetupMachine? Machine = null, string? LogDirectory = null, string? Folder = null, bool HeadlessOwner = false)
{
    /// <summary>The folder a command works in when none is named.</summary>
    public string CurrentFolder => Folder ?? Environment.CurrentDirectory;
}
