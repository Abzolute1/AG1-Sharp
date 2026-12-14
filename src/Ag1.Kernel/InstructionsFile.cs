using Ag1.Kernel.Context;

namespace Ag1.Kernel;

/// <summary>
/// A workspace's project instructions file as the Host read it (2026-12-10): its name, its first bytes and its whole size. This is what
/// crosses from the Host to the Kernel; the Kernel decides from it what the model is given (<see cref="ProjectInstructions"/>), and why
/// it is given nothing, so the Host never names a type that words a message for a model.
/// </summary>
public sealed class InstructionsFile
{
    /// <summary>The most of the file the Host reads and the model is given: <see cref="ProjectInstructions.MaxBytes"/>.</summary>
    public const int MaxBytes = ProjectInstructions.MaxBytes;

    /// <summary>The file <paramref name="file"/>, <paramref name="bytes"/> long, which begins with <paramref name="start"/>.</summary>
    public InstructionsFile(string file, ReadOnlySpan<byte> start, long bytes)
    {
        File = file;
        Bytes = bytes;
        Loaded = ProjectInstructions.From(file, start, bytes, out string? problem);
        Problem = problem;
    }

    /// <summary>The names looked for in the workspace's root, in order: <see cref="ProjectInstructions.FileNames"/>.</summary>
    public static IReadOnlyList<string> FileNames => ProjectInstructions.FileNames;

    /// <summary>The file's name as the workspace holds it.</summary>
    public string File { get; }

    /// <summary>The file's size, in bytes.</summary>
    public long Bytes { get; }

    /// <summary>What the model is given; null when it is given nothing of the file.</summary>
    public ProjectInstructions? Loaded { get; }

    /// <summary>Whether the model is given the file.</summary>
    public bool IsLoaded => Loaded is not null;

    /// <summary>How many of the file's bytes the model is given.</summary>
    public long SentBytes => Loaded?.SentBytes ?? 0;

    /// <summary>Why the model is given nothing of the file, in plain words; null when it is given the file.</summary>
    public string? Problem { get; }
}
