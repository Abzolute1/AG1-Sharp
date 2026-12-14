namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The scripted Host every Settings page is shown with in a debug build's gallery (<c>AG1S_DESKTOP_SAMPLES</c>): each area adds its own
/// answers, in the contract's bodies, so a page is seen filled, empty, failing and in progress without a key, a model or a download.
/// </summary>
public static class SampleSettings
{
    /// <summary>A scripted Host with every area's answers.</summary>
    public static SampleSettingsCalls Build()
    {
        var calls = new SampleSettingsCalls();
        LocalModelSamples.Install(calls);
        BackendSamples.Install(calls);
        UsageSamples.Install(calls);
        BehaviourSamples.Install(calls);
        AccessSamples.Install(calls);
        ConnectionSamples.Install(calls);
        FolderSamples.Install(calls);
        WebSearchSamples.Install(calls);
        return calls;
    }
}
