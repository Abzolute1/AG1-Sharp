using System.Globalization;
using Ag1.Contracts.Ipc;

namespace Ag1.Host.LocalModels.Fit;

/// <summary>
/// Whether a model fits this PC, and how to load it (the "spec awareness" the owner asked for on 2026-12-03, at least as smart as
/// LM Studio's about sizes). The memory of each way is <see cref="FitMemory"/>'s; this chooses among the ways, in this order:
/// <list type="number">
/// <item><description>everything on the graphics card, KV cache f16, at the largest of 32K, 64K and 128K tokens (never past what the
/// model was trained for) that fits;</description></item>
/// <item><description>everything on the graphics card at 32K with the KV cache at q8_0, half the memory for a small loss;</description></item>
/// <item><description>part on the processor at 32K: a mixture-of-experts model keeps every layer on the card and the experts of as few
/// layers as needed in system memory (<c>--n-cpu-moe</c>), which is much faster than moving whole layers; a dense model keeps as
/// many of its last layers on the card as fit (llama.cpp offloads the last ones);</description></item>
/// <item><description>the same at 8K, when 32K does not fit at all (on the processor alone too);</description></item>
/// <item><description>otherwise it is too large for this PC.</description></item>
/// </list>
/// With no graphics card worth using, it runs on the processor when it fits in system memory. Threads are the physical cores, the
/// batches llama.cpp's defaults (2048 and 512), flash attention on (llama.cpp's "auto" turns it on wherever the build supports it).
/// When the header does not say enough for the estimate, it says it cannot estimate and why, and suggests nothing.
/// </summary>
internal static class FitEstimator
{
    private const int Base = 32_768;
    private const int Short = 8_192;
    private const int Batch = 2_048;
    private const int UBatch = 512;

    /// <summary>The longer contexts tried when everything fits on the graphics card, longest first.</summary>
    private static readonly int[] Larger = [131_072, 65_536];

    /// <summary>The estimate for <paramref name="shape"/> (or, without one, why there is none) on a PC with <paramref name="budget"/>.</summary>
    public static FitPlan Suggest(ModelShape? shape, string? reason, FitBudget budget)
    {
        ArgumentNullException.ThrowIfNull(budget);
        if (shape is null)
        {
            return new FitPlan(FitVerdicts.Unknown, "Cannot estimate: " + (reason ?? "the file does not say enough about the model") + ".", null, null, budget);
        }

        int context = (int)Math.Min(shape.TrainedContext, Base);
        if (!budget.HasGpu)
        {
            FitPlan processor = Evaluate(shape, budget, Choice(shape, budget, context, 0, 0, "f16"));
            FitPlan brief = context > Short ? Evaluate(shape, budget, Choice(shape, budget, Short, 0, 0, "f16")) : processor;
            return string.Equals(processor.Verdict, FitVerdicts.TooLarge, StringComparison.Ordinal) && !string.Equals(brief.Verdict, FitVerdicts.TooLarge, StringComparison.Ordinal) ? brief : processor;
        }

        int[] larger = [.. Larger.Where(size => size > context && size <= shape.TrainedContext)];
        foreach (int size in larger.Append(context))
        {
            FitChoice full = Choice(shape, budget, size, shape.Layers, 0, "f16");
            if (FitMemory.Of(shape, full).Gpu <= budget.GpuUsable)
            {
                return Evaluate(shape, budget, full);
            }
        }

        FitChoice smaller = Choice(shape, budget, context, shape.Layers, 0, "q8_0");
        if (FitMemory.Of(shape, smaller).Gpu <= budget.GpuUsable)
        {
            return Evaluate(shape, budget, smaller);
        }

        FitPlan split = Evaluate(shape, budget, Split(shape, budget, context));
        if (!string.Equals(split.Verdict, FitVerdicts.TooLarge, StringComparison.Ordinal) || context <= Short)
        {
            return split;
        }

        FitPlan shorter = Evaluate(shape, budget, Split(shape, budget, Short));
        return string.Equals(shorter.Verdict, FitVerdicts.TooLarge, StringComparison.Ordinal) ? split : shorter;
    }

    /// <summary>
    /// <paramref name="plan"/> with the micro-batch as large as the batch, when the fit has the room for it (D-P8-97, 2026-12-04): on
    /// Qwen 4, a micro-batch of 2048 beside a batch of 2048 read prompts about 2.4 times as fast as 512 (1,800 against 765 tokens a
    /// second) for 272 MiB more graphics memory, and it changes nothing in what is computed. The larger micro-batch is counted in the
    /// estimate like any other choice; when it does not fit beside the rest, the plan stays as it was. Only a plan that uses the
    /// graphics card and fits is changed.
    /// </summary>
    public static FitPlan WholeBatch(ModelShape shape, FitPlan plan, FitBudget budget)
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(budget);
        if (plan.Choice is not { } choice || choice.GpuLayers == 0 || choice.UBatch >= choice.Batch || string.Equals(plan.Verdict, FitVerdicts.TooLarge, StringComparison.Ordinal))
        {
            return plan;
        }

        FitChoice whole = choice with { UBatch = choice.Batch };
        FitNeed need = FitMemory.Of(shape, whole);
        return need.Gpu <= budget.GpuUsable && need.Cpu <= budget.RamUsable ? Evaluate(shape, budget, whole) : plan;
    }

    /// <summary>The verdict for <paramref name="shape"/> loaded as <paramref name="choice"/> on a PC with <paramref name="budget"/>.</summary>
    public static FitPlan Evaluate(ModelShape shape, FitBudget budget, FitChoice choice)
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentNullException.ThrowIfNull(budget);
        ArgumentNullException.ThrowIfNull(choice);
        FitNeed need = FitMemory.Of(shape, choice);
        bool gpuFits = need.Gpu <= budget.GpuUsable || choice.GpuLayers == 0;
        bool ramFits = need.Cpu <= budget.RamUsable;
        string context = Tokens(choice.Context);
        if (!gpuFits || !ramFits)
        {
            string have = budget.HasGpu ? $"{Sizes.Words(budget.GpuUsable)} of graphics memory and {Sizes.Words(budget.RamUsable)} of system memory" : $"{Sizes.Words(budget.RamUsable)} of system memory and no graphics card it can use";
            return new FitPlan(FitVerdicts.TooLarge, $"Too large for this PC: at {context} of context it needs about {Sizes.Words(need.Total)}, and this PC can give it {have}.", choice, need, budget);
        }

        if (choice.GpuLayers == 0)
        {
            string why = budget.HasGpu ? "with no layers on the graphics card" : "as no graphics card with enough memory was found";
            return new FitPlan(FitVerdicts.Cpu, $"Runs on the processor only, which is slow, {why}: about {Sizes.Words(need.Cpu)} of system memory at {context} of context.", choice, need, budget);
        }

        if (choice.GpuLayers >= shape.Layers && choice.CpuMoeLayers == 0)
        {
            return new FitPlan(FitVerdicts.Gpu, $"Fits fully on the {budget.GpuName}: about {Sizes.Words(need.Gpu)} of its {Sizes.Words(budget.GpuTotal)} at {context} of context.", choice, need, budget);
        }

        string where = choice.CpuMoeLayers > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{choice.CpuMoeLayers} of {shape.Layers} layers keep their experts in system memory")
            : string.Create(CultureInfo.InvariantCulture, $"{choice.GpuLayers} of {shape.Layers} layers run on the graphics card");
        return new FitPlan(FitVerdicts.Partial, $"Fits with part on the processor, slower: {where}. About {Sizes.Words(need.Gpu)} on the {budget.GpuName} and {Sizes.Words(need.Cpu)} in system memory at {context} of context.", choice, need, budget);
    }

    /// <summary>
    /// The estimate for a file known only by its size (a model pasted from Hugging Face, before its download): its weights alone must
    /// be in memory, so one larger than this PC can give is too large; otherwise it cannot be estimated exactly, and the numbers are said.
    /// </summary>
    public static FitPlan BySize(long bytes, FitBudget budget)
    {
        ArgumentNullException.ThrowIfNull(budget);
        string have = budget.HasGpu ? $"{Sizes.Words(budget.GpuUsable)} of graphics memory and {Sizes.Words(budget.RamUsable)} of system memory" : $"{Sizes.Words(budget.RamUsable)} of system memory";
        return bytes > budget.GpuUsable + budget.RamUsable
            ? new FitPlan(FitVerdicts.TooLarge, $"Too large for this PC: its weights alone take {Sizes.Words(bytes)}, and this PC can give it {have}.", null, null, budget)
            : new FitPlan(FitVerdicts.Unknown, $"Cannot estimate exactly before the download: its weights take {Sizes.Words(bytes)}, and this PC can give it {have}.", null, null, budget);
    }

    /// <summary>A context length as people say it: 32K, 128K, 4,096.</summary>
    public static string Tokens(int context) => context % 1_024 == 0 && context >= 4_096
        ? string.Create(CultureInfo.InvariantCulture, $"{context / 1_024}K tokens")
        : string.Create(CultureInfo.InvariantCulture, $"{context:N0} tokens");

    /// <summary>The least that has to leave the graphics card at <paramref name="context"/>: experts of the first layers, or whole layers.</summary>
    private static FitChoice Split(ModelShape shape, FitBudget budget, int context)
    {
        if (shape.IsMixture)
        {
            for (int keptBack = 1; keptBack <= shape.Layers; keptBack++)
            {
                FitChoice choice = Choice(shape, budget, context, shape.Layers, keptBack, "f16");
                if (FitMemory.Of(shape, choice).Gpu <= budget.GpuUsable)
                {
                    return choice;
                }
            }
        }

        for (int onGpu = shape.Layers - 1; onGpu > 0; onGpu--)
        {
            FitChoice choice = Choice(shape, budget, context, onGpu, 0, "f16");
            if (FitMemory.Of(shape, choice).Gpu <= budget.GpuUsable)
            {
                return choice;
            }
        }

        return Choice(shape, budget, context, 0, 0, "f16");
    }

    private static FitChoice Choice(ModelShape shape, FitBudget budget, int context, int gpuLayers, int cpuMoe, string kv) =>
        new(context, gpuLayers, shape.IsMixture ? cpuMoe : 0, Batch, UBatch, budget.PhysicalCores, kv, FlashAttention: true);
}
