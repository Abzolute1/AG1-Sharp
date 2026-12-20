using System.Diagnostics;

namespace Ag1.ToolHost.Tests.Support;

/// <summary>
/// A small .NET solution for the toolchain tests (audit 2026-12-02, T1 and T2): a library with a <c>PackageReference</c> to
/// <c>System.CommandLine</c> and an xunit.v3 test project, both of which this repository itself restores, so their packages are
/// in this machine's NuGet cache. The package folder the tests grant is filled from that cache with this machine's own
/// <c>dotnet</c>, outside every container, read-only towards the cache: the user's real cache never gets an access entry.
/// </summary>
internal static class FixtureSolution
{
    /// <summary>The machine's own NuGet global packages folder.</summary>
    public static string MachineCache =>
        Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } configured
            ? configured
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");

    /// <summary>The .NET SDK's install under Program Files.</summary>
    public static string Sdk => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet");

    /// <summary>Git for Windows under Program Files.</summary>
    public static string Git => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git");

    /// <summary>Writes the solution into <paramref name="root"/>.</summary>
    public static void Write(string root)
    {
        // Exercise a completely offline restore. The launcher supplies the read-only cache, and
        // a missing package should be identified immediately, without a failed network request.
        Put(root, "NuGet.Config", """<configuration><packageSources><clear /></packageSources></configuration>""");
        Put(root, "global.json", """{ "sdk": { "version": "10.0.100", "rollForward": "latestMajor" }, "test": { "runner": "Microsoft.Testing.Platform" } }""");
        Put(root, "Fx.slnx", """<Solution><Project Path="Calc/Calc.csproj" /><Project Path="Calc.Tests/Calc.Tests.csproj" /></Solution>""");
        Put(root, @"Calc\Calc.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable></PropertyGroup>
              <ItemGroup><PackageReference Include="System.CommandLine" Version="2.0.16" /></ItemGroup>
            </Project>
            """);
        Put(root, @"Calc\Adder.cs", """
            namespace Calc;

            public static class Adder
            {
                public static int Add(int a, int b) => a + b;

                public static string Describe() => new System.CommandLine.RootCommand("calc").Description ?? string.Empty;
            }
            """);
        Put(root, @"Calc.Tests\Calc.Tests.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><Nullable>enable</Nullable></PropertyGroup>
              <ItemGroup><PackageReference Include="xunit.v3" Version="4.0.3" /><ProjectReference Include="..\Calc\Calc.csproj" /></ItemGroup>
            </Project>
            """);
        Put(root, @"Calc.Tests\AdderTests.cs", """
            using Xunit;

            namespace Calc.Tests;

            public sealed class AdderTests
            {
                [Fact]
                public void Adds() => Assert.Equal(5, Calc.Adder.Add(2, 3));

                [Fact]
                public void Describes() => Assert.Equal("calc", Calc.Adder.Describe());
            }
            """);
    }

    /// <summary>
    /// Fills <paramref name="cache"/> with exactly the packages the solution at <paramref name="root"/> needs, from the machine's
    /// cache read as a local feed, offline. Lock the versions selected there. A fallback folder only guarantees an exact
    /// match, and a clean machine may have a newer transitive dependency than the requested minimum. Remove the
    /// solution's <c>obj</c> so that the build in the container still has to restore for itself.
    /// </summary>
    public static async Task<bool> FillCacheAsync(string root, string cache)
    {
        (int exit, _) = await RunAsync(Path.Combine(Sdk, "dotnet.exe"), root, "restore", "Fx.slnx", "--use-lock-file", "--source", MachineCache, "--packages", cache, "-p:NuGetAudit=false");
        foreach (string obj in (string[])[Path.Combine(root, "Calc", "obj"), Path.Combine(root, "Calc.Tests", "obj")])
        {
            if (Directory.Exists(obj))
            {
                Directory.Delete(obj, recursive: true);
            }
        }

        return exit == 0;
    }

    /// <summary>Runs git outside every container, as the user would.</summary>
    public static Task<(int Exit, string Output)> GitOutsideAsync(string root, params string[] arguments) =>
        RunAsync(Path.Combine(Git, "cmd", "git.exe"), root, arguments);

    private static void Put(string root, string relative, string text)
    {
        string path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static async Task<(int Exit, string Output)> RunAsync(string program, string directory, params string[] arguments)
    {
        var start = new ProcessStartInfo(program) { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        Task<string> error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        return (process.ExitCode, await output + await error);
    }
}
