namespace Ag1.Host.LocalModels;

/// <summary>
/// The local model the server would be started with now (2026-12-03): a model of the library whose file is usable, that fits this PC,
/// and whose backend (pinned, else the default) has its server program. It counts as a model a session can use before its server runs:
/// the desktop starts the server from its saved settings when it is chosen or a message is sent.
/// </summary>
/// <param name="ModelId">Its id in the library.</param>
/// <param name="Name">Its name as a person reads it, such as "Qwen 3.6 35B-A3B".</param>
/// <param name="Alias">The name the server serves it by: its file's name without the extension.</param>
/// <param name="Quantisation">How its weights are stored, such as <c>Q4_K_XL</c>; null when unknown.</param>
/// <param name="ContextLength">The context length its settings start it with; null when left to llama.cpp.</param>
/// <param name="Vision">Whether it takes images: a vision projector lies beside it, and the server is started with it (<c>--mmproj</c>).</param>
internal sealed record LocalStartable(string ModelId, string Name, string Alias, string? Quantisation, int? ContextLength, bool Vision = false);
