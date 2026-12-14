using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Host.LocalModels.Fit;
using Ag1.Host.LocalModels.Gguf;
using Ag1.Host.LocalModels.Library;
using Ag1.Security.Windows.Machine;

namespace Ag1.Host.LocalModels;

/// <summary>The local-model service's records as the wire carries them.</summary>
internal static class LocalBodies
{
    /// <summary>A model of the library, with its fit on this PC with the suggested settings.</summary>
    public static LocalModelBody Model(LibraryModel model, FitPlan? fit, string? backendId)
    {
        ArgumentNullException.ThrowIfNull(model);
        GgufFacts? facts = model.Facts;
        return new LocalModelBody(
            model.Entry.Id,
            facts is null ? Path.GetFileNameWithoutExtension(model.Entry.Path) : ModelNames.Readable(facts.Name),
            model.Entry.Path,
            model.Parts,
            model.Bytes,
            model.Entry.Source,
            facts?.Architecture,
            facts?.Parameters,
            facts?.SizeLabel,
            facts?.Quantisation,
            facts?.TrainedContext,
            facts?.ChatTemplate ?? false,
            facts?.Experts is { } experts ? string.Create(CultureInfo.InvariantCulture, $"{experts.Total} experts, {experts.Used} used") : null,
            model.Projector,
            model.Problem is { } problem ? Sentence(problem) : null,
            fit is null ? null : Fit(fit),
            backendId);
    }

    /// <summary>An estimate on the wire.</summary>
    public static FitBody Fit(FitPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        FitChoice? choice = plan.Choice;
        FitNeed? need = plan.Need;
        return new FitBody(
            plan.Verdict,
            plan.Words,
            choice is null ? null : new SuggestedBody(choice.Context, choice.GpuLayers, choice.CpuMoeLayers, choice.Batch, choice.UBatch, choice.Threads, choice.KvCache, choice.FlashAttention),
            need?.Gpu ?? 0,
            need?.Cpu ?? 0,
            need?.Weights ?? 0,
            need?.Kv ?? 0,
            need?.Compute ?? 0,
            plan.Budget.GpuUsable,
            plan.Budget.RamUsable);
    }

    /// <summary>This PC on the wire.</summary>
    public static MachineBody Machine(MachineFacts machine, FitBudget budget)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(budget);
        return new MachineBody(
            machine.RamBytes,
            machine.RamAvailableBytes,
            budget.RamUsable,
            machine.PhysicalCores,
            machine.LogicalCores,
            [.. machine.Gpus.Select(static gpu => new GpuBody(gpu.Name, Vendor(gpu.VendorId), gpu.DedicatedBytes, gpu.NvidiaDriver ?? gpu.DriverVersion))],
            machine.CpuName,
            budget.GpuName,
            budget.GpuUsable);
    }

    /// <summary>A reason that starts in lower case, as a sentence.</summary>
    public static string Sentence(string reason) =>
        reason.Length == 0 ? reason : char.ToUpperInvariant(reason[0]) + reason[1..] + (reason.EndsWith('.') ? string.Empty : ".");

    private static string Vendor(uint id) => id switch
    {
        GpuFacts.Nvidia => "NVIDIA",
        GpuFacts.Amd => "AMD",
        GpuFacts.Intel => "Intel",
        _ => "other",
    };
}
