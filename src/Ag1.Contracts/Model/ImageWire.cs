namespace Ag1.Contracts.Model;

/// <summary>Whose rule an image's token estimate follows (<see cref="ImageCost"/>).</summary>
public enum ImageWire
{
    /// <summary>Anthropic Messages.</summary>
    Anthropic = 0,

    /// <summary>OpenAI's Chat Completions and Responses, and remote OpenAI-compatible servers.</summary>
    OpenAi,

    /// <summary>Gemini.</summary>
    Gemini,

    /// <summary>A llama.cpp server on this PC or the owner's network, with a vision projector.</summary>
    Local,
}
