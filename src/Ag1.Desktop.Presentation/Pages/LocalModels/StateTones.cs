using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>The tone of each fit verdict on the wire.</summary>
public static class StateTones
{
    /// <summary>
    /// The tone of <paramref name="verdict"/>: fitting on the graphics card is fine; running partly or wholly on the processor, or not at
    /// all, is a problem the person should see; a file that says too little has no tone.
    /// </summary>
    public static StateTone Of(string? verdict) => verdict switch
    {
        FitVerdicts.Gpu => StateTone.Fine,
        FitVerdicts.Partial or FitVerdicts.Cpu or FitVerdicts.TooLarge => StateTone.Problem,
        _ => StateTone.None,
    };
}
