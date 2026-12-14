# Third-party notices

AG1 Sharp is MIT-licensed (see `LICENSE`). It is a clean-room C# implementation: no code is copied from the
AG1, AG1W or Argentum repositories that informed its design (see design spec §2 and ADR-09).

This file names every component in the software bill of materials that gate step G8 generates
(`artifacts/gates/P<n>/sbom/bom.json`). The gate fails if a component of the SBOM is not named here.
Versions are pinned in `Directory.Packages.props` and in each project's `packages.lock.json`.

## Shipped in release binaries

These are linked into, or shipped beside, the executables published so far (`ag1s-journal`, `ag1s-probe`).

| Component | Licence | Use |
|---|---|---|
| Microsoft.Data.Sqlite | MIT | journal storage |
| Microsoft.Data.Sqlite.Core | MIT | journal storage |
| SQLitePCLRaw.bundle_e_sqlite3 | Apache-2.0 | SQLite binding |
| SQLitePCLRaw.core | Apache-2.0 | SQLite binding |
| SQLitePCLRaw.provider.e_sqlite3 | Apache-2.0 | SQLite binding |
| SQLitePCLRaw.lib.e_sqlite3 | Apache-2.0 | ships `e_sqlite3.dll`; SQLite itself is in the public domain |
| System.CommandLine | MIT | command-line parsing |
| Microsoft.Extensions.Logging.Abstractions | MIT | logging interfaces and the LoggerMessage generator |
| Microsoft.Extensions.DependencyInjection.Abstractions | MIT | dependency of the logging abstractions |
| Microsoft.DotNet.ILCompiler | MIT | Native AOT compiler and runtime |
| runtime.win-x64.Microsoft.DotNet.ILCompiler | MIT | Native AOT compiler and runtime |
| runtime.win-arm64.Microsoft.DotNet.ILCompiler | MIT | Native AOT compiler and runtime |
| Microsoft.NET.ILLink.Tasks | MIT | trimming at publish time |

The .NET runtime libraries compiled into Native AOT executables are MIT-licensed (© .NET Foundation and contributors).

## Build-time source generation (not shipped)

The Windows API bindings of `Ag1.Security.Windows` and `Ag1.Probe` are generated at build time. The generator
and the metadata it reads are not part of any published binary; only the generated declarations are compiled in.

| Component | Licence | Use |
|---|---|---|
| Microsoft.Windows.CsWin32 | MIT | source generator for Windows API bindings |
| Microsoft.Windows.SDK.Win32Metadata | Microsoft Windows SDK licence terms (`sdk_license.txt` in the package) | Windows API metadata read by the generator |
| Microsoft.Windows.WDK.Win32Metadata | Microsoft Windows SDK licence terms (`sdk_license.txt` in the package) | Windows driver-kit API metadata read by the generator |
| Microsoft.Windows.SDK.Win32Docs | Microsoft Windows SDK licence terms (https://aka.ms/WinSDKLicenseURL) | API documentation read by the generator |

## Build-time analyzers (not shipped)

| Component | Licence | Use |
|---|---|---|
| Meziantou.Analyzer | MIT | static analysis |
| Roslynator.Analyzers | Apache-2.0 | static analysis |
| SecurityCodeScan.VS2019 | LGPL-3.0-or-later | static analysis; used unmodified at build time only |
| Microsoft.CodeAnalysis.BannedApiAnalyzers | MIT | banned-API enforcement |
| Microsoft.CodeAnalysis.Analyzers | MIT | analyzer authoring rules |
| Microsoft.CodeAnalysis.CSharp | MIT | analyzer authoring and analyzer tests |
| Microsoft.CodeAnalysis.Common | MIT | analyzer authoring and analyzer tests |
| NETStandard.Library | MIT | reference assemblies for the analyzer project |
| Microsoft.NETCore.Platforms | MIT | dependency of NETStandard.Library |
| System.Buffers | MIT | dependency of the Roslyn packages |
| System.Collections.Immutable | MIT | dependency of the Roslyn packages |
| System.Memory | MIT | dependency of the Roslyn packages |
| System.Numerics.Vectors | MIT | dependency of the Roslyn packages |
| System.Reflection.Metadata | MIT | dependency of the Roslyn packages |
| System.Runtime.CompilerServices.Unsafe | MIT | dependency of the Roslyn packages |
| System.Text.Encoding.CodePages | MIT | dependency of the Roslyn packages |
| System.Threading.Tasks.Extensions | MIT | dependency of the Roslyn packages |

## Test-only (not shipped)

| Component | Licence | Use |
|---|---|---|
| xunit.v3 | Apache-2.0 | test framework |
| xunit.v3.assert | Apache-2.0 | test framework |
| xunit.v3.common | Apache-2.0 | test framework |
| xunit.v3.core.mtp-v2 | Apache-2.0 | test framework |
| xunit.v3.extensibility.core | Apache-2.0 | test framework |
| xunit.v3.mtp-v2 | Apache-2.0 | test framework |
| xunit.v3.runner.common | Apache-2.0 | test framework |
| xunit.v3.runner.inproc.console | Apache-2.0 | test framework |
| xunit.analyzers | Apache-2.0 | test framework analyzers |
| FsCheck | BSD-3-Clause | property-based testing |
| FsCheck.Xunit.v3 | BSD-3-Clause | property-based testing |
| FSharp.Core | MIT | dependency of FsCheck |
| Microsoft.Extensions.TimeProvider.Testing | MIT | fake clock |
| Microsoft.Testing.Platform | MIT | test host |
| Microsoft.Testing.Platform.MSBuild | MIT | test host |
| Microsoft.Testing.Extensions.CodeCoverage | Microsoft Software License (proprietary, free to use) | coverage collection |
| Microsoft.Testing.Extensions.TrxReport | MIT | test reports |
| Microsoft.Testing.Extensions.TrxReport.Abstractions | MIT | test reports |
| Microsoft.Testing.Extensions.Telemetry | MIT | dependency of the test host; telemetry is disabled by the gate |
| Microsoft.ApplicationInsights | MIT | dependency of the test host |
| Microsoft.Bcl.AsyncInterfaces | MIT | dependency of the test framework |
| Microsoft.DiaSymReader | MIT | dependency of coverage collection |
| Microsoft.Extensions.DependencyModel | MIT | dependency of coverage collection |
| Microsoft.Win32.Registry | MIT | dependency of the test framework |
| Mono.Cecil | MIT | dependency of coverage collection |
| System.Security.AccessControl | MIT | dependency of the test framework |

## Desktop app (shipped in `ag1s-desktop`, P6)

`ag1s-desktop.exe` is an unpackaged, self-contained WinUI 3 app (plan revision 70, design notes C2). The
Windows App SDK's five components of §3.2, each 2.6.5 (B-P6-01 option B, plan revision 103), bring their dependencies,
each locked with its content hash. The SDK's metapackage and its AI, ML, Search, Widgets and DWrite components are not used.

| Component | Licence | Use |
|---|---|---|
| Microsoft.WindowsAppSDK.Base | Microsoft Software License Terms, Windows App SDK (`license.txt` in the package) | component of the Windows App SDK |
| Microsoft.WindowsAppSDK.Foundation | Microsoft Software License Terms, Windows App SDK | component of the Windows App SDK |
| Microsoft.WindowsAppSDK.WinUI | Microsoft Software License Terms, Windows App SDK | WinUI 3 |
| Microsoft.WindowsAppSDK.InteractiveExperiences | Microsoft Software License Terms, Windows App SDK | component of the Windows App SDK |
| Microsoft.WindowsAppSDK.Runtime | Microsoft Software License Terms, Windows App SDK | the self-contained runtime |
| Microsoft.Web.WebView2 | BSD-style licence of Microsoft (`LICENSE.txt` in the package) | dependency of WinUI, not used by the desktop |
| Microsoft.Windows.SDK.BuildTools | Microsoft Windows SDK licence terms (https://aka.ms/WinSDKLicenseURL) | build-time tools, not shipped |
| Microsoft.Windows.SDK.BuildTools.MSIX | Microsoft Windows SDK licence terms (`sdk_license.txt` in the package) | build-time tools, not shipped |
| CommunityToolkit.Mvvm | MIT | observable properties of the view models |

Fonts, bundled in `ag1s-desktop` under `Fonts\` (contract 9). They come from the `geist` package 1.5.1 of
`https://github.com/vercel/geist-font`, © 2023 Vercel in collaboration with basement.studio, under the SIL Open Font
License 1.1, whose text is `Fonts\OFL.txt`.

| File | Bytes | SHA-256 |
|---|---|---|
| `Geist-Regular.ttf` | 71,112 | `5e7c3b25da393b1619253c655f95c5d123184759a4961562add5b0f5386e63c9` |
| `Geist-Medium.ttf` | 72,132 | `0987db2030200a6b4a45d03398057c27733977b09bde67b8d0afc26b8b8d0768` |
| `Geist-SemiBold.ttf` | 72,064 | `1a39b98de7a1cf5a8006ed9c37059e4a8e78811b8a00a7248baae7b2afb09527` |
| `GeistMono-Regular.ttf` | 69,936 | `dee3e2532c8db2b36dced0b9ddf9834e4b5a83ba8afecd01be0a97d4b0c13d7f` |
| `GeistMono-Medium.ttf` | 70,008 | `0b3a59c0273781c4d2b3713cf5f8cffebb25a060ebfde415c74ec61465657fcc` |
| `GeistMono-SemiBold.ttf` | 69,900 | `33fb979d7648795716625b3f0aa2698405a6dc268c324c2a2e44e1cd4f801317` |
| `OFL.txt` | 4,368 | `930853ee1daa68554d9e35c8a9175affb74f699fad9a5da6ee5ebe76379d9137` |

## Guided fuzzing (test only, not shipped)

These are used only by `tests/Ag1.Fuzz.Runner` (`ag1s-fuzz`) and the release-only guided fuzzing step of `run P5`
(plan revision 69, design notes).

| Component | Licence | Use |
|---|---|---|
| SharpFuzz | MIT | libFuzzer entry point and assembly instrumentation |
| SharpFuzz.Common | MIT | dependency of SharpFuzz |
| dnlib | MIT | dependency of SharpFuzz: reads and rewrites assemblies for instrumentation |

The libFuzzer driver `libfuzzer-dotnet-windows.exe` (MIT, release v2025.05.02.0904 of `Metalnem/libfuzzer-dotnet`) is
not in the repository or the SBOM. The release-only step runs it only after it checks the file's pinned SHA-256.

## Local tools (not shipped)

| Component | Licence | Use |
|---|---|---|
| CycloneDX (dotnet tool) | Apache-2.0 | generates the SBOM |

## Fonts and design references

The desktop client bundles Geist and Geist Mono under the SIL Open Font License 1.1, named with each file's SHA-256
under "Desktop app" above.

## Provider marks

Settings names each model provider with its own mark, taken from the provider's official website icon
(`src/Ag1.Desktop/Assets/Providers`): Anthropic, OpenAI, Google (Gemini), xAI, DeepSeek, Mistral AI and OpenRouter. Each mark is a
trademark of its owner, used only to identify that provider, unaltered, never as AG1 Sharp's own and never to suggest endorsement.
Where a file is missing, Settings shows the provider's first letter instead. Before a public release, each owner's brand terms are to
be checked again and a mark removed where they do not allow this use.
