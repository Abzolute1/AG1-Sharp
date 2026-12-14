namespace Ag1.Host.LocalModels.Library;

/// <summary>
/// The vision projector of a model: an <c>mmproj</c> GGUF file in the same folder. With several, the one whose name shares the longest
/// beginning with the model's (ignoring case) is taken, and among equals the first by name; a folder per model, as LM Studio and
/// Hugging Face lay them out, has only one.
/// </summary>
internal static class Projectors
{
    /// <summary>The projector beside the model file <paramref name="modelPath"/>, or null.</summary>
    public static string? Beside(string modelPath)
    {
        string? folder = Path.GetDirectoryName(modelPath);
        if (folder is null || !Directory.Exists(folder))
        {
            return null;
        }

        string model = Path.GetFileNameWithoutExtension(modelPath);
        return Directory.EnumerateFiles(folder, "*.gguf")
            .Where(static file => Path.GetFileName(file).Contains("mmproj", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(file => Shared(model, Path.GetFileNameWithoutExtension(file)))
            .ThenBy(static file => file, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }

    private static int Shared(string first, string second)
    {
        int length = 0;
        while (length < first.Length && length < second.Length && char.ToUpperInvariant(first[length]) == char.ToUpperInvariant(second[length]))
        {
            length++;
        }

        return length;
    }
}
