namespace Ag1.Desktop.Views.Settings;

/// <summary>What the General and About topics need of the window besides its shared state.</summary>
/// <param name="Hello">The window's Windows Hello, which the approval dialog asks too.</param>
/// <param name="NotificationsAvailable">Whether Windows can show this app's notifications.</param>
/// <param name="BuildId">The build's id, as the Host's handshake checks it.</param>
internal sealed record SettingsWindowFacts(Presentation.Approvals.IHelloVerifier Hello, bool NotificationsAvailable, string BuildId);
