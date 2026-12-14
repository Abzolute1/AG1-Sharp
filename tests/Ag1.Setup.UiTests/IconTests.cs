using Ag1.Setup.UiTests.Support;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.LibraryLoader;

namespace Ag1.Setup.UiTests;

/// <summary>
/// The built <c>ag1s-setup.exe</c> carries AG1's own icon and no other: its one icon group holds, image for image, the images of
/// <c>src/Ag1.Desktop/Assets/AppIcon.ico</c>, read from the program's resources as Explorer reads them.
/// </summary>
public sealed class IconTests
{
    private const ushort GroupIcon = 14;
    private const ushort Icon = 3;

    [Fact]
    public void The_setup_program_s_icon_is_AG1_s_own_image_for_image()
    {
        byte[] file = File.ReadAllBytes(Path.Combine(RigSandbox.RepositoryRoot, "src", "Ag1.Desktop", "Assets", "AppIcon.ico"));
        List<byte[]> expected = IcoImages(file);

        List<(nint Name, byte[] Group)> groups = Resources.Groups(SetupProcess.Executable());

        (_, byte[] group) = Assert.Single(groups);
        int count = BitConverter.ToUInt16(group, 4);
        Assert.Equal(expected.Count, count);
        List<byte[]> images = Resources.Images(SetupProcess.Executable(), group);
        for (int index = 0; index < count; index++)
        {
            // The entry's description (size, colours, bits) and the image itself, each as the file has them.
            Assert.Equal(file.AsSpan(6 + (16 * index), 12).ToArray(), group.AsSpan(6 + (14 * index), 12).ToArray());
            Assert.Equal(expected[index], images[index]);
        }
    }

    /// <summary>The images of an .ico file, in its directory's order.</summary>
    private static List<byte[]> IcoImages(byte[] file)
    {
        Assert.Equal(1, BitConverter.ToUInt16(file, 2));
        int count = BitConverter.ToUInt16(file, 4);
        var images = new List<byte[]>(count);
        for (int index = 0; index < count; index++)
        {
            int entry = 6 + (16 * index);
            int size = BitConverter.ToInt32(file, entry + 8);
            int offset = BitConverter.ToInt32(file, entry + 12);
            images.Add(file.AsSpan(offset, size).ToArray());
        }

        return images;
    }

    /// <summary>A program's icon resources, read from it as data (nothing of it runs).</summary>
    private static class Resources
    {
        public static unsafe List<(nint Name, byte[] Group)> Groups(string program)
        {
            using FreeLibrarySafeHandle module = Load(program);
            var names = new List<nint>();
            UiNative.EnumResourceNames(Raw(module), new PCWSTR((char*)GroupIcon), (_, _, name, _) =>
            {
                names.Add((nint)name.Value);
                return true;
            }, 0);
            return [.. names.Select(name => (name, Read(module, name, GroupIcon)))];
        }

        public static List<byte[]> Images(string program, byte[] group)
        {
            using FreeLibrarySafeHandle module = Load(program);
            int count = BitConverter.ToUInt16(group, 4);
            var images = new List<byte[]>(count);
            for (int index = 0; index < count; index++)
            {
                ushort id = BitConverter.ToUInt16(group, 6 + (14 * index) + 12);
                images.Add(Read(module, id, Icon));
            }

            return images;
        }

        private static FreeLibrarySafeHandle Load(string program)
        {
            FreeLibrarySafeHandle module = UiNative.LoadLibraryEx(program, LOAD_LIBRARY_FLAGS.LOAD_LIBRARY_AS_DATAFILE | LOAD_LIBRARY_FLAGS.LOAD_LIBRARY_AS_IMAGE_RESOURCE);
            Assert.False(module.IsInvalid, program + " could not be read for its resources.");
            return module;
        }

        private static unsafe byte[] Read(FreeLibrarySafeHandle module, nint name, ushort type)
        {
            HRSRC found = UiNative.FindResource(Raw(module), new PCWSTR((char*)name), new PCWSTR((char*)type));
            Assert.False(found.IsNull, "A resource the icon group names is missing.");
            HGLOBAL loaded = UiNative.LoadResource(Raw(module), found);
            uint size = UiNative.SizeofResource(Raw(module), found);
            return new ReadOnlySpan<byte>(UiNative.LockResource(loaded), (int)size).ToArray();
        }

        private static HMODULE Raw(FreeLibrarySafeHandle module) => (HMODULE)module.DangerousGetHandle();
    }
}
