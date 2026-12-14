using System.Reflection;
using Ag1.Cli.Setup;
using Ag1.Setup;
using Ag1.Setup.Art;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Markup;

namespace Ag1.Installer;

/// <summary>
/// The setup application, defined in code as the desktop's is (so it stays internal, and answers type lookups with the provider the
/// XAML compiler generates in its second pass). It reads the machine (the user's own, or a sandbox when the command line names one), the welcome's
/// facts and the chosen art, and opens the one window.
/// </summary>
internal sealed class SetupApp : Application, IXamlMetadataProvider
{
#if AG1_XAML_PROVIDER
    private readonly Ag1_Installer_XamlTypeInfo.XamlMetaDataProvider _types = new();
#else
    private readonly Microsoft.UI.Xaml.XamlTypeInfo.XamlControlsXamlMetaDataProvider _types = new();
#endif
    private SetupWindow? _window;

    public SetupApp()
    {
        FocusVisualKind = FocusVisualKind.HighVisibility;
    }

    public IXamlType GetXamlType(Type type) => _types.GetXamlType(type);

    public IXamlType GetXamlType(string fullName) => _types.GetXamlType(fullName);

    public XmlnsDefinition[] GetXmlnsDefinitions() => _types.GetXmlnsDefinitions();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Resources.MergedDictionaries.Add(new Microsoft.UI.Xaml.Controls.XamlControlsResources());
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("ms-appx:///Themes/Setup.xaml") });

        // A sandbox only by an argument on the command line, which a double-click never gives: see SetupSandbox.
        SetupSandbox? sandbox = SetupSandbox.FromArguments(Environment.GetCommandLineArgs());
        ISetupMachine machine = sandbox is null ? new WindowsSetupMachine() : sandbox.Machine();
        string version = typeof(SetupApp).Assembly.GetName().Version?.ToString(3) ?? "0";
        SetupFacts facts = SetupFacts.Read(machine, version, SetupFacts.DriveFreeSpace);
        var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        var model = new SetupWindowModel(machine, facts, action => queue.TryEnqueue(() => action()), sandbox is null ? null : sandbox.Pace, () => SetupFacts.Read(machine, version, SetupFacts.DriveFreeSpace));
        _window = new SetupWindow(model, ChosenArt(sandbox), sandbox);
        if (sandbox is null)
        {
            _window.Activate();
        }
        else
        {
            // The pictures are taken unseen, as the desktop's are: nobody at the machine sees them, and no other window loses the focus.
            _window.AppWindow.IsShownInSwitchers = false;
            UnseenWindow.Show(WinRT.Interop.WindowNative.GetWindowHandle(_window), _window.Activate);
        }
    }

    /// <summary>The art the build chose (<c>Ag1SetupArt</c> in the project file), or the sandbox's.</summary>
    private static ArtKind ChosenArt(SetupSandbox? sandbox)
    {
        string? chosen = sandbox?.Art ?? typeof(SetupApp).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(static attribute => string.Equals(attribute.Key, "Ag1SetupArt", StringComparison.Ordinal))?.Value;
        return Enum.TryParse(chosen, ignoreCase: true, out ArtKind kind) ? kind : ArtKind.Threads;
    }
}
