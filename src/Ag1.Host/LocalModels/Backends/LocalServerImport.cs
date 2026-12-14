using System.Globalization;
using Ag1.Domain.Errors;
using Ag1.Host.LocalModels.Library;
using Ag1.Host.LocalModels.Settings;

namespace Ag1.Host.LocalModels.Backends;

/// <summary>
/// Reads the desktop's <c>local-server.txt</c> once into local models, so what the owner tuned by hand is not lost (owner's decisions of
/// 2026-12-03, "the owner's own tuned build always wins"): its <c>executable=</c> folder becomes a backend by reference, named as his
/// and made the default; its <c>--model</c> joins the library where it lies, and that model's folder is watched (so downloads go there
/// too); and its arguments become that model's saved settings, each
/// flag a setting stands for as that setting and the rest as extra arguments, with the backend pinned. The harness's own flags (the
/// address, the port, the name) are left to the harness. Nothing is copied, moved or started, and a model that already has settings
/// keeps them.
/// </summary>
internal static class LocalServerImport
{
    /// <summary>The name the owner's own build is given.</summary>
    public const string OwnName = "Your tuned llama.cpp";

    /// <summary>The library's word for a model this import added.</summary>
    public const string Source = "imported";

    private static readonly Dictionary<string, string> Typed = new(StringComparer.Ordinal)
    {
        ["-c"] = SettingCatalog.Context,
        ["--ctx-size"] = SettingCatalog.Context,
        ["-ngl"] = SettingCatalog.GpuLayers,
        ["--n-gpu-layers"] = SettingCatalog.GpuLayers,
        ["--gpu-layers"] = SettingCatalog.GpuLayers,
        ["-ncmoe"] = SettingCatalog.CpuMoe,
        ["--n-cpu-moe"] = SettingCatalog.CpuMoe,
        ["-t"] = SettingCatalog.Threads,
        ["--threads"] = SettingCatalog.Threads,
        ["-b"] = SettingCatalog.Batch,
        ["--batch-size"] = SettingCatalog.Batch,
        ["-ub"] = SettingCatalog.UBatch,
        ["--ubatch-size"] = SettingCatalog.UBatch,
        ["-fa"] = SettingCatalog.Flash,
        ["--flash-attn"] = SettingCatalog.Flash,
        ["--temp"] = SettingCatalog.Temperature,
        ["--top-p"] = SettingCatalog.TopP,
        ["--top-k"] = SettingCatalog.TopK,
        ["--min-p"] = SettingCatalog.MinP,
    };

    private static readonly string[] HarnessSwitches = ["--jinja", "--no-jinja", "--webui", "--no-webui"];

    /// <summary>Reads <paramref name="file"/> into the library and the backends once; false when there was nothing to read.</summary>
    public static bool Run(string file, ModelLibrary library, BackendStore backends)
    {
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(backends);
        if (library.ImportedLocalServer || !File.Exists(file))
        {
            return false;
        }

        (string? executable, string? arguments) = Read(file);
        string? backendId = null;
        if (executable is not null && File.Exists(executable))
        {
            backendId = backends.Add(executable, OwnName, "The build named in local-server.txt, used where it lies.", makeDefault: true).Backend.Id;
        }

        IReadOnlyList<string> split = WindowsCommandLine.Split(arguments ?? string.Empty);
        if (ModelOf(split) is { } model && File.Exists(model))
        {
            try
            {
                string id = library.Add(model, Source).Entry.Id;

                // Its folder is watched from now on, so the models beside it are found and a downloaded one goes there too.
                library.Scan(Path.GetDirectoryName(Path.GetFullPath(model)));
                if (library.SettingsOf(id).Values is not { Count: > 0 })
                {
                    library.SaveSettings(id, new SavedSettings(Settings(split), backendId, Exact: true));
                }
            }
            catch (Ag1Exception)
            {
                // A model file that cannot be read stays out of the library; the backend is kept.
            }
        }

        library.MarkImported();
        return true;
    }

    /// <summary>
    /// The settings <paramref name="arguments"/> stand for, so that <see cref="LlamaArguments.Build"/> gives every one of them back
    /// (order aside): each flag a setting stands for as that setting, written as the owner wrote it; a value a setting does not take, a
    /// key cache and value cache of different types, and every flag no setting stands for go to the extra arguments as written, in order.
    /// The harness's own flags (model, name, address, port, template, web page, conversations) are left to the harness.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Settings(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var extra = new List<string>();
        string? keys = null;
        string? cachedValues = null;
        for (int index = 0; index < arguments.Count; index++)
        {
            string flag = arguments[index];
            string? value = index + 1 < arguments.Count && !IsFlag(arguments[index + 1]) ? arguments[index + 1] : null;
            int taken = value is null ? 0 : 1;
            if (flag is "-ctk" or "--cache-type-k" && value is not null)
            {
                keys = value;
            }
            else if (flag is "-ctv" or "--cache-type-v" && value is not null)
            {
                cachedValues = value;
            }
            else if (Typed.TryGetValue(flag, out string? key))
            {
                // A flag without its value (an old "-fa") is kept as written: the build it was written for reads it so.
                if (value is null || !Keep(values, key, value))
                {
                    extra.AddRange(value is null ? [flag] : [flag, value]);
                }
            }
            else if (flag is "--mmap" or "--no-mmap" or "--mlock")
            {
                values[flag is "--mlock" ? SettingCatalog.Mlock : SettingCatalog.Mmap] = flag is "--no-mmap" ? "off" : "on";
                taken = 0;
            }
            else if (flag is "-lm" or "--load-mode" && LoadMode(value) is { } mode)
            {
                values[SettingCatalog.Mmap] = mode.Mmap;
                values[SettingCatalog.Mlock] = mode.Mlock;
            }
            else if (SettingCatalog.HarnessFlags.Contains(flag, StringComparer.Ordinal))
            {
                taken = HarnessSwitches.Contains(flag, StringComparer.Ordinal) ? 0 : taken;
            }
            else
            {
                // A value after it is kept too, as the next word.
                extra.Add(flag);
                taken = 0;
            }

            index += taken;
        }

        // The setting gives both caches one type; anything else stays as written.
        bool shared = keys is not null && string.Equals(keys, cachedValues, StringComparison.Ordinal) && Keep(values, SettingCatalog.KvCache, keys);
        if (!shared)
        {
            extra.AddRange(keys is null ? [] : ["--cache-type-k", keys]);
            extra.AddRange(cachedValues is null ? [] : ["--cache-type-v", cachedValues]);
        }

        if (extra.Count > 0)
        {
            // The owner's own words, kept as written: not checked against the settings, as the file was not written for them.
            values[SettingCatalog.Extra] = WindowsCommandLine.Join(extra);
        }

        return values;
    }

    /// <summary>What <c>--load-mode</c> means for the two memory settings; null for a mode they cannot say (<c>auto</c> is their default, <c>dio</c> stays extra).</summary>
    private static (string Mmap, string Mlock)? LoadMode(string? mode) => mode switch
    {
        "none" => ("off", "off"),
        "mmap" => ("on", "off"),
        "mlock" => ("off", "on"),
        "mmap+mlock" => ("on", "on"),
        _ => null,
    };

    /// <summary>The <c>executable=</c> and <c>arguments=</c> of the file, as the desktop reads them.</summary>
    private static (string? Executable, string? Arguments) Read(string file)
    {
        string? executable = null;
        string? arguments = null;
        foreach (string line in File.ReadAllLines(file))
        {
            int equals = line.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0 || line.TrimStart().StartsWith('#'))
            {
                continue;
            }

            string key = line[..equals].Trim();
            string value = line[(equals + 1)..].Trim();
            executable = string.Equals(key, "executable", StringComparison.OrdinalIgnoreCase) ? value.Trim('"') : executable;
            arguments = string.Equals(key, "arguments", StringComparison.OrdinalIgnoreCase) ? value : arguments;
        }

        return (executable, arguments);
    }

    private static string? ModelOf(IReadOnlyList<string> arguments)
    {
        for (int index = 0; index + 1 < arguments.Count; index++)
        {
            if (arguments[index] is "-m" or "--model")
            {
                return arguments[index + 1];
            }
        }

        return null;
    }

    /// <summary>
    /// Keeps a value its setting takes exactly as written (so the server is started with the owner's own words); false for one it does
    /// not take, or would write differently, which then stays in the extra arguments as written.
    /// </summary>
    private static bool Keep(Dictionary<string, string> values, string key, string raw)
    {
        try
        {
            // "all" layers is written 999 for every build; the owner's own "all" stays as written.
            string kept = SettingValues.Normalize(SettingCatalog.Find(key)!, raw);
            if (string.Equals(kept, raw, StringComparison.Ordinal) && !string.Equals(kept, SettingCatalog.All, StringComparison.Ordinal))
            {
                values[key] = kept;
                return true;
            }
        }
        catch (Ag1Exception)
        {
            // Kept as written instead.
        }

        return false;
    }

    private static bool IsFlag(string argument) => argument.StartsWith('-') && !double.TryParse(argument, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
}
