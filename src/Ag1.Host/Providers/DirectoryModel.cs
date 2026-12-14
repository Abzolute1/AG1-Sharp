using Ag1.Domain.Providers;

namespace Ag1.Host.Providers;

/// <summary>One model in a <see cref="DirectorySnapshot"/>.</summary>
/// <param name="Id">Its profile id.</param>
/// <param name="Facts">What is known of it.</param>
/// <param name="Profile">How to reach it; null for a model on a wire this build lacks.</param>
/// <param name="Available">Whether a session can use it now.</param>
/// <param name="Shown">Whether the picker offers it.</param>
/// <param name="Tested">Whether a real turn has completed with its provider.</param>
internal sealed record DirectoryModel(string Id, ModelFacts Facts, ProviderProfile? Profile, bool Available, bool Shown, bool Tested);
