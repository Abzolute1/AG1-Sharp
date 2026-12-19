using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Pages;

internal static class LocalModelPageSetup
{
    internal static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static (LocalModelsViewModel Page, SampleSettingsCalls Host) Make(bool owner = true)
    {
        var host = new SampleSettingsCalls(owner);
        LocalModelSamples.Install(host);
        return (new LocalModelsViewModel(host, new InlineUi()), host);
    }
}
