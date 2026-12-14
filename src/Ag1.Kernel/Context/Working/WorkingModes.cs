using Ag1.Contracts.Events;

namespace Ag1.Kernel.Context.Working;

/// <summary>
/// The fixed modes (context pass 2B): each a share of the usable window <c>U = W − answer − margin</c>, with a floor and a cap in tokens,
/// and a deep low-water mark at 60 % of the ceiling, so that one rewrite frees two fifths of the working memory and the next is far away.
/// </summary>
/// <remarks>
/// Why these shares (audit 2026-12-02, section R): accuracy falls with length well before the advertised window, and faster for open
/// models (NoLiMa; Context Rot; LOCA-bench, a frontier model from 96 to 34 between 8K and 128K); a verbose open model collapses near 16K
/// while Qwen 3.6 27B holds to 32K, and frontier models barely care between 24K and 48K (NVIDIA, 2611.05306). So Lean caps at 32K, where
/// the open models the owner runs still hold; Balanced at 64K, beyond the range the frontier models were shown indifferent in; Roomy at
/// 160K, the plan's large-window cap (G-01). The floors keep a working conversation possible on a small window, and none goes below twice
/// the stable head, which the request gate requires.
/// </remarks>
internal static class WorkingModes
{
    /// <summary>The low-water mark of a fixed mode, as a share of its ceiling.</summary>
    public const decimal LowWaterShare = 0.60m;

    /// <summary>The share, floor and cap of each fixed mode.</summary>
    public static (decimal Share, int Floor, int Cap) Shape(WorkingMode mode) => mode switch
    {
        WorkingMode.Lean => (0.30m, 12_000, 32_000),
        WorkingMode.Balanced => (0.50m, 16_000, 64_000),
        WorkingMode.Roomy => (0.80m, 24_000, 160_000),
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Only Lean, Balanced and Roomy are shares of the window."),
    };

    /// <summary>The room a window leaves for the request: <c>W − answer − margin</c>, at least 1.</summary>
    public static int Usable(int window, int output, int margin) => Math.Max(1, window - output - margin);

    /// <summary>The least ceiling that leaves the conversation room besides the stable head: twice the head and a page more, within the usable room.</summary>
    public static int Least(int usable, int head) => Math.Min(usable, (2 * head) + 1_024);

    /// <summary>The working memory of a fixed mode or a ceiling the owner gave.</summary>
    public static WorkingChoice Fixed(WorkingSetting setting, int window, int output, int margin, int head)
    {
        int usable = Usable(window, output, margin);
        int wanted = setting.Mode switch
        {
            WorkingMode.Fixed => setting.Ceiling ?? usable,
            _ => Shaped(setting.Mode, usable),
        };
        int ceiling = Math.Max(Least(usable, head), Math.Min(wanted, usable));
        return new WorkingChoice(setting.Mode, ceiling, Floor(ceiling * LowWaterShare), wanted > usable ? WorkingReason.Room : WorkingReason.Setting);
    }

    private static int Shaped(WorkingMode mode, int usable)
    {
        (decimal share, int floor, int cap) = Shape(mode);
        return Math.Min(cap, Math.Max(floor, Floor(usable * share)));
    }

    private static int Floor(decimal value) => (int)Math.Floor(value);
}
