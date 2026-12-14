using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Kernel.Verification;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.Support;

/// <summary>What the <c>check</c> tests share: the calls, the pinned programs, the results and the bench.</summary>
internal static class CheckBench
{
    private const string Toolchains = "C:/toolchains/";

    private static int _calls;

    public static string Hex(Sha256Digest digest) => Convert.ToHexStringLower(digest.ToArray());

    public static int Index(IReadOnlyList<EventPayload> events, Func<EventPayload, bool> match) =>
        events.Select((payload, index) => (payload, index)).Single(pair => match(pair.payload)).index;

    public static IReadOnlyList<ModelEvent> Call(string tool, string arguments) =>
        ModelScript.Call(("c" + Interlocked.Increment(ref _calls).ToString(CultureInfo.InvariantCulture), tool, arguments));

    /// <summary>The last tool result of request <paramref name="request"/>, from inside its envelope.</summary>
    public static string Result(ReactiveModel model, int request)
    {
        string content = model.Requests[request].Messages.OfType<ToolResultMessage>().Last().Content;
        int open = content.IndexOf('\n', StringComparison.Ordinal);
        return content[(open + 1)..];
    }

    public static InterpreterIdentity Pin(string program) => ScriptedToolHost.Pinned(VerifierSet.ProgramPrefix + program, Toolchains + program);

    public static ToolHostEnvironment Environment(params string[] programs) =>
        new([ContainmentTier.ReadOnly, ContainmentTier.Write], [.. programs.Select(Pin)]);

    public static System.Text.Json.JsonElement Detected(params string[] markers)
    {
        using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(
            "{\"markers\":[" + string.Join(',', markers.Select(static marker => "\"" + marker + "\"")) + "],\"scripts\":[],\"cmakeDirectories\":[]}");
        return document.RootElement.Clone();
    }

    /// <summary>Puts <paramref name="bench"/> in the autonomous mode, so a check runs without an approval, and pins <paramref name="programs"/>.</summary>
    public static async Task AutonomousAsync(KernelBench bench, ReactiveModel model, params string[] programs)
    {
        Configure(bench, model, programs);
        await bench.SetModeAsync(SessionMode.Autonomous);
    }

    public static void Configure(KernelBench bench, ReactiveModel model, params string[] programs)
    {
        bench.ModelOverride = model;
        bench.Tools.Environment = Environment(programs);
    }
}
