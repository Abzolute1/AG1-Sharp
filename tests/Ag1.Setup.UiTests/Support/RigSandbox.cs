using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Ag1.Setup.UiTests.Support;

/// <summary>
/// One sandbox for the setup program, under <c>artifacts/installer/sandbox</c>: a release of small stand-in files with a true manifest
/// (the executables' names, the contained folder, the icon, the guide, and a runtime's worth of libraries), and the folders the
/// sandboxed machine keeps the user's places and registry values in. Nothing outside it is written.
/// </summary>
internal sealed class RigSandbox
{
    private RigSandbox(string root) => Root = root;

    /// <summary>The repository's root, found from the test's own folder.</summary>
    public static string RepositoryRoot { get; } = FindRoot();

    /// <summary>Where every picture goes.</summary>
    public static string Pictures => Path.Combine(RepositoryRoot, "artifacts", "installer");

    /// <summary>The sandbox's folder.</summary>
    public string Root { get; }

    /// <summary>The release in it.</summary>
    public string Release => Path.Combine(Root, "release");

    /// <summary>Where an installation lands in it.</summary>
    public string InstallDirectory => Path.Combine(Root, "Local", "Programs", "AG1Sharp");

    /// <summary>The Start-menu shortcut's place in it.</summary>
    public string Shortcut => Path.Combine(Root, "Roaming", "Microsoft", "Windows", "Start Menu", "Programs", "AG1 Sharp.lnk");

    /// <summary>The sandboxed user's PATH, once setup wrote it.</summary>
    public string PathFile => Path.Combine(Root, "registry", "path.txt");

    /// <summary>The sandboxed uninstall entry, once setup wrote it.</summary>
    public string EntryFile => Path.Combine(Root, "registry", "uninstall.txt");

    /// <summary>A fresh sandbox named <paramref name="name"/>, with its release.</summary>
    public static RigSandbox Create(string name)
    {
        string root = Path.Combine(Pictures, "sandbox", name);
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        var sandbox = new RigSandbox(root);
        sandbox.WriteRelease();
        return sandbox;
    }

    /// <summary>What the window found cut off when it last laid out its page (<c>layout.txt</c>, written only in a sandbox).</summary>
    public string LayoutFile => Path.Combine(Root, "layout.txt");

    /// <summary>Says that <paramref name="programs"/> run from the installation, as the sandboxed machine reads it.</summary>
    public void Running(params string[] programs)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(EntryFile)!);
        File.WriteAllLines(Path.Combine(Root, "registry", "running.txt"), programs);
    }

    /// <summary>A sandbox named <paramref name="name"/> whose installation's folder is exactly <paramref name="length"/> characters.</summary>
    public static RigSandbox CreateLong(string name, int length)
    {
        int room = length - Path.Combine(Pictures, "sandbox", name, "Local", "Programs", "AG1Sharp").Length;
        Assert.True(room >= 0, "The repository's folder is too deep for a path of " + length);
        return Create(name + new string('x', room));
    }

    /// <summary>Puts an earlier installation in place, as an earlier setup would have left it.</summary>
    public void InstallEarlier()
    {
        Directory.CreateDirectory(InstallDirectory);
        File.WriteAllText(Path.Combine(InstallDirectory, "ag1s.exe"), "client, earlier");
        File.WriteAllText(Path.Combine(InstallDirectory, "old-only.dll"), "left by an earlier version");
        Directory.CreateDirectory(Path.GetDirectoryName(EntryFile)!);
        File.WriteAllText(EntryFile, "DisplayName=AG1 Sharp\nDisplayVersion=0.0.9\n");
        File.WriteAllText(PathFile, @"C:\Tools;%USERPROFILE%\bin;" + InstallDirectory);
    }

    /// <summary>Puts a file in the release that its manifest does not name, as a tampered download would have.</summary>
    public void Tamper() => File.WriteAllText(Path.Combine(Release, "planted.dll"), "not in the manifest");

    private void WriteRelease()
    {
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["ag1s.exe"] = Filler("client", 4_200_000),
            ["ag1s-host.exe"] = Filler("host", 11_800_000),
            ["ag1s-desktop.exe"] = Filler("desktop", 180_000),
            ["ag1s-setup.exe"] = Filler("setup", 160_000),
            ["contained/ag1s-toolhost.exe"] = Filler("toolhost", 3_100_000),
            ["contained/ag1s-probe.exe"] = Filler("probe", 1_200_000),
            ["Assets/AppIcon.ico"] = Filler("icon", 128_953),
            ["Guide/user-guide.md"] = Encoding.UTF8.GetBytes("# AG1 Sharp user guide\n"),
        };
        for (int index = 0; index < 420; index++)
        {
            files[string.Create(CultureInfo.InvariantCulture, $"runtime/lib{index:000}.dll")] = Filler("lib" + index, 8_000 + (index * 80));
        }

        var manifest = new StringBuilder("{\n");
        foreach ((string relative, byte[] content) in files)
        {
            string path = Path.Combine(Release, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, content);
            manifest.Append("  \"").Append(relative).Append("\": \"").Append(Convert.ToHexStringLower(SHA256.HashData(content))).Append("\",\n");
        }

        manifest.Length -= 2;
        manifest.Append("\n}\n");
        File.WriteAllText(Path.Combine(Release, "manifest.json"), manifest.ToString());
    }

    private static byte[] Filler(string seed, int length)
    {
        byte[] bytes = new byte[length];
        byte[] pattern = Encoding.UTF8.GetBytes(seed);
        for (int index = 0; index < bytes.Length; index++)
        {
            bytes[index] = pattern[index % pattern.Length];
        }

        return bytes;
    }

    private static string FindRoot()
    {
        for (string? at = AppContext.BaseDirectory; at is not null; at = Path.GetDirectoryName(at))
        {
            if (File.Exists(Path.Combine(at, "Ag1.slnx")))
            {
                return at;
            }
        }

        throw new InvalidOperationException("The repository's root (Ag1.slnx) was not found above " + AppContext.BaseDirectory);
    }
}
