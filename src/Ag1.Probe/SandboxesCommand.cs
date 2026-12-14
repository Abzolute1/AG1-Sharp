using System.CommandLine;
using System.Globalization;
using Ag1.Domain.Containment;
using Ag1.Security.Windows;
using Ag1.Security.Windows.Profiles;

namespace Ag1.Probe;

/// <summary>
/// <c>sandboxes</c>: prints how many AppContainers have an entry in Windows' table of this sign-in, and how many of them carry a
/// name of AG1 Sharp's that is still registered (2026-12-03). It reads and changes nothing; run before and after a test run, it
/// shows whether the run started containers that never ran before (a run on the tests' pool adds none once each slot has run).
/// </summary>
internal static class SandboxesCommand
{
    public static Command Create()
    {
        var command = new Command("sandboxes", "Print how many sandboxes have run in this sign-in.");
        command.SetAction(_ =>
        {
            IReadOnlySet<string>? entries = AppContainerTable.Entries();
            if (entries is null)
            {
                Console.Error.WriteLine("Windows did not say which sandboxes have run in this sign-in.");
                return 1;
            }

            IReadOnlyList<string> registered = ContainmentMaintenance.RegisteredProfiles();
            int pooled = registered.Count(static name => name.StartsWith(CapabilityNames.ContainerPrefix + "7e57", StringComparison.Ordinal));
            SandboxTableReading? ours = AppContainerTable.Read(registered);
            Console.Out.WriteLine(string.Create(CultureInfo.InvariantCulture, $"entries {entries.Count}"));
            Console.Out.WriteLine(string.Create(CultureInfo.InvariantCulture, $"registered-ag1s {registered.Count} (of the tests' pools {pooled}), with an entry {ours?.Own ?? 0}"));
            Console.Out.WriteLine(string.Create(CultureInfo.InvariantCulture, $"warn-at {AppContainerTable.WarnAt}  measured-full {AppContainerTable.MeasuredFull}"));
            return 0;
        });
        return command;
    }
}
